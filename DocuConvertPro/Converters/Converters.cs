using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace DocuConvertPro.Converters
{
    public class BoolToBrushConverter : IValueConverter
    {
        private static readonly OrderedDictionary<string, Brush> _brushCache = [];

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool boolValue && parameter is string param)
            {
                var parts = param.Split('|');
                if (parts.Length == 2)
                {
                    var colorName = boolValue ? parts[0].Trim() : parts[1].Trim();
                    if (!_brushCache.TryGetValue(colorName, out var brush))
                    {
                        try
                        {
                            brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colorName));
                            brush.Freeze();
                            _brushCache[colorName] = brush;
                        }
                        catch { return Brushes.Transparent; }
                    }
                    return brush;
                }
            }
            return Brushes.Transparent;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    public class BoolToTextConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool boolValue && parameter is string param)
            {
                var parts = param.Split('|');
                if (parts.Length == 2)
                    return boolValue ? parts[0] : parts[1];
            }
            return value;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    public class BoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value is bool boolValue && boolValue ? Visibility.Visible : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => value is Visibility visibility && visibility == Visibility.Visible;
    }

    public class StringToBoolConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value is string stringValue && parameter is string param
               && string.Equals(stringValue, param, StringComparison.OrdinalIgnoreCase);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => value is bool boolValue && boolValue && parameter is string param ? param : Binding.DoNothing;
    }
}
