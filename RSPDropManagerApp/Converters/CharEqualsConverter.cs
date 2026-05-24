using System;
using System.Globalization;
using System.Windows.Data;

namespace RSPDropManagerApp.Converters
{
    public class CharEqualsConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is char c && parameter is string s && s.Length > 0)
            {
                return c == s[0];
            }
            return false;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            // not used
            if (value is bool b && b && parameter is string s && s.Length > 0)
            {
                return s[0];
            }
            return Binding.DoNothing;
        }
    }
}
