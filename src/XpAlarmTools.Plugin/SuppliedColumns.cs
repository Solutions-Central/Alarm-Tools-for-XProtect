using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace XpAlarmTools.Plugin
{
    /// <summary>
    /// Adds the columns other plugins supply (<see cref="SourceCamerasRelay"/>; Intrusion Central's Panel and Area)
    /// to an alarm list, right after its Source column, each showing the value its publisher gave for the row's
    /// source. No columns are added until a publisher sends some, so without one the list stays as XProtect made it.
    ///
    /// NOT A SUPPORTED XPROTECT API. The columns are XProtect's own column class (GridViewColumnEx), because the
    /// list saves its layout by walking every column as that class; their headers carry no text tag, so that save,
    /// the column chooser and sorting all pass them by. XProtect only rearranges its columns when it first builds
    /// a list page, before these are added. They cannot be sorted on, are not in the column chooser, and start at
    /// their default width each time. UI thread only.
    /// </summary>
    internal static class SuppliedColumns
    {
        private const double DefaultWidth = 150;
        private const string GridColumnTypeName = "GridViewColumnEx";
        private const string SourceHeaderTag = "Source";

        /// <summary>Marks a header as one of these columns (XProtect's headers carry their column's name as text).</summary>
        private sealed class Marker
        {
            public Marker(string title) => Title = title;

            public string Title { get; }
        }

        private sealed class State
        {
            public int Version = -1;
        }

        private static readonly ConditionalWeakTable<ListView, State> States = new ConditionalWeakTable<ListView, State>();

        /// <summary>Twice a second for each list page: adds the columns once there are some, and refreshes them when a publisher sends new values.</summary>
        public static void Sync(ListView rows)
        {
            State state = States.GetValue(rows, _ => new State());
            int version = SourceCamerasRelay.Instance.ColumnsVersion;
            if (state.Version == version) return;
            state.Version = version;

            try
            {
                if (!(rows.View is GridView grid)) return;
                IReadOnlyList<string> titles = SourceCamerasRelay.Instance.ColumnTitles;
                if (titles.Count == 0) return;

                Type? columnType = grid.Columns.Select(c => c.GetType()).FirstOrDefault(t => t.Name == GridColumnTypeName);
                if (columnType == null)
                {
                    PluginLog.InfoOnce(nameof(SuppliedColumns), "type", "The alarm list has no columns of XProtect's own kind; the supplied columns are not added.");
                    return;
                }

                int insertAt = AfterSource(grid);
                foreach (string title in titles)
                {
                    GridViewColumn? column = grid.Columns.FirstOrDefault(c => (c.Header as GridViewColumnHeader)?.Tag is Marker marker && marker.Title == title);
                    if (column == null)
                    {
                        column = (GridViewColumn)Activator.CreateInstance(columnType);
                        column.Header = new GridViewColumnHeader { Content = title, Tag = new Marker(title), HorizontalContentAlignment = HorizontalAlignment.Left };
                        columnType.GetProperty("ConfiguredWidth")?.SetValue(column, DefaultWidth);
                        column.Width = DefaultWidth;
                        grid.Columns.Insert(Math.Min(insertAt, grid.Columns.Count), column);
                        PluginLog.InfoOnce(nameof(SuppliedColumns), "added|" + title, "Column \"" + title + "\" added to the alarm lists.");
                    }

                    insertAt = grid.Columns.IndexOf(column) + 1;

                    // A new binding makes every row read its value again.
                    column.DisplayMemberBinding = new Binding("ObjectId") { Mode = BindingMode.OneWay, Converter = new ValueOf(title) };
                }
            }
            catch (Exception ex)
            {
                PluginLog.ErrorOnce(nameof(SuppliedColumns), "sync", ex);
            }
        }

        /// <summary>Right after XProtect's Source column; at the end when it has none.</summary>
        private static int AfterSource(GridView grid)
        {
            for (int i = 0; i < grid.Columns.Count; i++)
            {
                if ((grid.Columns[i].Header as GridViewColumnHeader)?.Tag as string == SourceHeaderTag) return i + 1;
            }

            return grid.Columns.Count;
        }

        /// <summary>Row's source id (ObjectId) → the value a publisher gave for it under one title.</summary>
        private sealed class ValueOf : IValueConverter
        {
            private readonly string _title;

            public ValueOf(string title) => _title = title;

            public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
                value is Guid source && source != Guid.Empty ? SourceCamerasRelay.Instance.ColumnValue(source, _title) : string.Empty;

            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
        }
    }
}
