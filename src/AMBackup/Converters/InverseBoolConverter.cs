using System.Globalization;
using System.Windows.Data;

namespace AMBackup.Converters;

/// <summary>True becomes false and false becomes true, both ways. For the second of two radio buttons bound to one setting.</summary>
public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
}
