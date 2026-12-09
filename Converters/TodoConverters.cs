using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Converters
{
    /// <summary>
    /// Converts boolean to strikethrough text decoration
    /// </summary>
    public class StrikethroughConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool isCompleted && isCompleted)
            {
                return TextDecorations.Strikethrough;
            }
            return null;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    /// <summary>
    /// Converts TodoPriority to brush color
    /// </summary>
    public class PriorityBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is TodoPriority priority)
            {
                return priority switch
                {
                    TodoPriority.Low => new SolidColorBrush(Color.FromRgb(149, 165, 166)),
                    TodoPriority.Normal => new SolidColorBrush(Color.FromRgb(52, 152, 219)),
                    TodoPriority.High => new SolidColorBrush(Color.FromRgb(230, 126, 34)),
                    TodoPriority.Urgent => new SolidColorBrush(Color.FromRgb(231, 76, 60)),
                    _ => new SolidColorBrush(Color.FromRgb(52, 152, 219))
                };
            }
            return new SolidColorBrush(Color.FromRgb(52, 152, 219));
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    /// <summary>
    /// Converts rollover count to brush color based on severity
    /// </summary>
    public class RolloverBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is int rolloverCount && rolloverCount > 0)
            {
                return rolloverCount switch
                {
                    <= 2 => new SolidColorBrush(Color.FromRgb(241, 196, 15)),   // Yellow
                    <= 4 => new SolidColorBrush(Color.FromRgb(230, 126, 34)),   // Orange
                    _ => new SolidColorBrush(Color.FromRgb(231, 76, 60))       // Red
                };
            }
            return new SolidColorBrush(Color.FromRgb(241, 196, 15));
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    /// <summary>
    /// Converts rollover count to visibility
    /// </summary>
    public class RolloverVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is int rolloverCount && rolloverCount > 0)
            {
                return Visibility.Visible;
            }
            return Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    /// <summary>
    /// Converts string to visibility (null or empty = collapsed)
    /// </summary>
    public class StringToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is string str && !string.IsNullOrWhiteSpace(str))
            {
                return Visibility.Visible;
            }
            return Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
