using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace StreamerPro4.Controls;

/// <summary>Visible si el número es 0 (para «no hay nada todavía»); si no, Collapsed.</summary>
public sealed class ZeroToVisibleConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int n && n == 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
