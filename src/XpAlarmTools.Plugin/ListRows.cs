using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using XpAlarmTools.Core;

namespace XpAlarmTools.Plugin
{
    /// <summary>Reads fields of the alarm list's rows (XProtect's ObservableAlarm / ObservableEvent) by property name.</summary>
    internal static class RowFields
    {
        private static readonly ConcurrentDictionary<(Type, string), PropertyInfo?> Properties = new ConcurrentDictionary<(Type, string), PropertyInfo?>();

        /// <summary>The row's message, as the list's Message column shows it.</summary>
        public static string? Message(object row) => Read(row, "Message");

        /// <summary>The row's source, as the list's Source column shows it.</summary>
        public static string? Source(object row) => Read(row, "Source");

        /// <summary>The first of these properties the row has a value for, as text.</summary>
        public static string? Read(object row, params string[] names)
        {
            foreach (string name in names)
            {
                PropertyInfo? property = Properties.GetOrAdd((row.GetType(), name), key => key.Item1.GetProperty(key.Item2, BindingFlags.Instance | BindingFlags.Public));
                object? value = property?.GetValue(row);
                if (value != null) return Convert.ToString(value, CultureInfo.CurrentCulture);
            }

            return null;
        }
    }

    /// <summary>
    /// The alarm list's Message column without the phrases <see cref="AlarmText"/> leaves out ("(Access Control
    /// Events)"). The column is XProtect's, bound to the row's Message; its binding gets a converter, so only what is
    /// shown changes. NOT A SUPPORTED XPROTECT API: the column is reached as XProtect builds the list.
    /// </summary>
    internal static class MessageColumn
    {
        private const string MessagePath = "Message";

        /// <summary>True when the list's Message column now leaves the phrases out.</summary>
        public static bool Clean(ListView rows)
        {
            if (!(rows.View is GridView grid)) return false;
            foreach (GridViewColumn column in grid.Columns)
            {
                if (!(column.DisplayMemberBinding is Binding binding) || binding.Path?.Path != MessagePath) continue;
                if (binding.Converter is CleanConverter) return true;
                if (binding.Converter != null) return false;
                column.DisplayMemberBinding = new Binding(MessagePath)
                {
                    Mode = BindingMode.OneWay,
                    Converter = CleanConverter.Instance,
                    StringFormat = binding.StringFormat,
                };
                return true;
            }

            return false;
        }

        private sealed class CleanConverter : IValueConverter
        {
            public static readonly CleanConverter Instance = new CleanConverter();

            public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is string text ? AlarmText.Clean(text) : value;

            public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
        }
    }

    /// <summary>A dark drop-down in the Smart Client's colours: the SDK's control set has none.</summary>
    internal static class DarkStyles
    {
        private const string Ns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";

        private static readonly Lazy<ResourceDictionary> Dictionary = new Lazy<ResourceDictionary>(() => (ResourceDictionary)XamlReader.Parse(
            "<ResourceDictionary " + Ns + ">" +
            "  <Style TargetType='ComboBoxItem'>" +
            "    <Setter Property='Foreground' Value='White'/>" +
            "    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBoxItem'>" +
            "      <Border x:Name='Bd' Padding='10,6' Background='Transparent'><ContentPresenter/></Border>" +
            "      <ControlTemplate.Triggers>" +
            "        <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Bd' Property='Background' Value='#FF3A3F42'/></Trigger>" +
            "        <Trigger Property='IsSelected' Value='True'><Setter TargetName='Bd' Property='Background' Value='#FF2477BD'/></Trigger>" +
            "      </ControlTemplate.Triggers>" +
            "    </ControlTemplate></Setter.Value></Setter>" +
            "  </Style>" +
            "  <Style TargetType='ComboBox'>" +
            "    <Setter Property='Foreground' Value='White'/>" +
            "    <Setter Property='Height' Value='32'/>" +
            "    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBox'>" +
            "      <Grid>" +
            "        <ToggleButton Focusable='False' ClickMode='Press' IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>" +
            "          <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'>" +
            "            <Border x:Name='B' Background='#FF1E1E1E' BorderBrush='#FF545C5F' BorderThickness='1' CornerRadius='2'>" +
            "              <Path HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,10,0' Data='M0,0 L4,4 L8,0' Stroke='#FFAFAFAF' StrokeThickness='1.5'/>" +
            "            </Border>" +
            "            <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='#FF8A9094'/></Trigger></ControlTemplate.Triggers>" +
            "          </ControlTemplate></ToggleButton.Template>" +
            "        </ToggleButton>" +
            "        <ContentPresenter IsHitTestVisible='False' Margin='10,0,28,0' VerticalAlignment='Center' Content='{TemplateBinding SelectionBoxItem}' ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' TextElement.Foreground='White'/>" +
            "        <Popup x:Name='PART_Popup' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' AllowsTransparency='True' Focusable='False'>" +
            "          <Border Background='#FF2B2B2B' BorderBrush='#FF545C5F' BorderThickness='1' MinWidth='{TemplateBinding ActualWidth}' MaxHeight='320'>" +
            "            <ScrollViewer><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/></ScrollViewer>" +
            "          </Border>" +
            "        </Popup>" +
            "      </Grid>" +
            "    </ControlTemplate></Setter.Value></Setter>" +
            "  </Style>" +
            "</ResourceDictionary>"));

        public static ComboBox ComboBox(System.Collections.IEnumerable items, object? selected, double width)
        {
            return new ComboBox
            {
                ItemsSource = items,
                SelectedItem = selected,
                Width = width,
                Style = (Style)Dictionary.Value[typeof(ComboBox)],
                ItemContainerStyle = (Style)Dictionary.Value[typeof(ComboBoxItem)],
            };
        }
    }
}
