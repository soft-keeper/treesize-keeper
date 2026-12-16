using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace TreesizeKeeper.Services
{
    /// <summary>Heat-map brush for the "占上一层" bar: light periwinkle at low percentages, vivid blue near 100%.</summary>
    public sealed class PercentToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            double p = 0;
            if (value is double) p = (double)value;
            else if (value != null) double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out p);
            if (double.IsNaN(p) || p < 0) p = 0;
            if (p > 100) p = 100;

            Color a, b;
            if (p >= 75)
            {
                a = Color.FromRgb(72, 112, 255);
                b = Color.FromRgb(34, 78, 238);
            }
            else if (p >= 45)
            {
                a = Color.FromRgb(128, 148, 255);
                b = Color.FromRgb(92, 118, 250);
            }
            else if (p >= 20)
            {
                a = Color.FromRgb(166, 172, 255);
                b = Color.FromRgb(150, 158, 252);
            }
            else
            {
                a = Color.FromRgb(194, 194, 255);
                b = Color.FromRgb(180, 180, 255);
            }

            var brush = new LinearGradientBrush(a, b, new Point(0, 0), new Point(1, 0));
            brush.Freeze();
            return brush;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
