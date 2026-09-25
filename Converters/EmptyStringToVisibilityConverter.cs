using System;
using System.Globalization;
using Avalonia.Data.Converters;

namespace VoiceShock.Converters;

/// <summary>
/// Converts a string to an IsVisible value: empty/whitespace -> true, otherwise false.
/// Used to show placeholder text while the transcription is still empty.
/// (Avalonia has no Visibility enum — bind the result to IsVisible.)
/// </summary>
public class EmptyStringToVisibilityConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return string.IsNullOrWhiteSpace(value as string);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}