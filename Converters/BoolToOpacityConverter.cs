using System;
using System.Globalization;
using Avalonia.Data.Converters;

namespace VoiceShock.Converters;

/// <summary>
/// Converts a bool to an opacity: true -> 1.0, false -> DimmedOpacity (default 0.55).
/// Used to visually de-emphasize disabled word rows.
/// </summary>
public class BoolToOpacityConverter : IValueConverter
{
    public double DimmedOpacity { get; set; } = 0.55;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is bool isEnabled)
        {
            return isEnabled ? 1.0 : DimmedOpacity;
        }
        return 1.0;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}