using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Export;

namespace SimpleAccountingAppNew.Views.Ui
{
    /// <summary>
    /// شريط طباعة/تصدير موحد فوق شاشة قسم (نقطة 11): زرّا
    /// «طباعة التقرير» و«تصدير التقرير» في كل قسم من أقسام
    /// خطة 4 التسعة وتبويبي اتحاد الملاك، يلتقطان جداول
    /// الشاشة الرئيسية المعروضة كما هي (عناوين وقيم بصيغة
    /// عرضها عبر ربط الأعمدة نفسه) ويمررانها لخدمة تقارير
    /// الأقسام الموحدة — مستند واحد للطباعة وExcel/PDF/CSV،
    /// بصلاحيتي Print/Export وتدقيق الإخراج المركزيين،
    /// وتقرير فارغ بتنبيه صريح بلا ملف أبيض. الزر معطّل من
    /// أول عرض لمن لا يملك صلاحيته، لا زر يظهر ثم يُرفض.
    /// </summary>
    public static class SectionReportToolbar
    {
        /// <summary>
        /// تغليف محتوى قسم بشريطه. مفتاح بلا تعريف في
        /// الكتالوج يرجع المحتوى كما هو بلا شريط.
        /// </summary>
        public static FrameworkElement Wrap(
            FrameworkElement content, string routeKey,
            Func<string?>? entityNameProvider = null)
        {
            SectionReportSpec? spec = SectionReportCatalog.Find(routeKey);
            if (spec == null) return content;

            var panel = new DockPanel
            {
                FlowDirection = FlowDirection.RightToLeft,
                LastChildFill = true
            };
            panel.SetResourceReference(
                Panel.BackgroundProperty, "UiContentBackgroundBrush");

            var toolbar = BuildToolbar(content, spec, entityNameProvider);
            DockPanel.SetDock(toolbar, Dock.Top);
            panel.Children.Add(toolbar);
            panel.Children.Add(content);
            return panel;
        }

        private static Border BuildToolbar(
            FrameworkElement content, SectionReportSpec spec,
            Func<string?>? entityNameProvider)
        {
            var border = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(20, 14, 20, 0),
                BorderThickness = new Thickness(1)
            };
            border.SetResourceReference(
                Border.BackgroundProperty, "UiSurfaceBrush");
            border.SetResourceReference(
                Border.BorderBrushProperty, "UiBorderBrush");

            var row = new WrapPanel
            {
                VerticalAlignment = VerticalAlignment.Center
            };
            var title = new TextBlock
            {
                Text = $"تقرير القسم: {spec.ReportTitle}",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 6),
                TextWrapping = TextWrapping.Wrap
            };
            title.SetResourceReference(
                TextBlock.ForegroundProperty, "UiTextBrush");
            row.Children.Add(title);

            var printButton = MakeButton(
                "طباعة التقرير", "UiPrimaryHoverBrush",
                AppPermission.Print);
            printButton.Click += async (_, _) =>
            {
                try
                {
                    SectionReportData data = Capture(
                        content, spec, entityNameProvider);
                    var result = await SectionReportService
                        .PrintAsync(data, spec);
                    if (!result.Success)
                    {
                        MessageBox.Show(
                            result.ErrorMessage ?? "تعذرت الطباعة.",
                            "طباعة التقرير", MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        "تعذرت طباعة التقرير: " + ex.Message,
                        "طباعة التقرير", MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            };
            row.Children.Add(printButton);

            var exportButton = MakeButton(
                "تصدير التقرير (Excel/PDF/CSV)",
                "UiNeutralButtonBrush", AppPermission.Export);
            exportButton.Click += async (_, _) =>
            {
                try
                {
                    SectionReportData data = Capture(
                        content, spec, entityNameProvider);
                    if (SectionReportService.ValidateForOutput(
                            data, spec) is string denied)
                    {
                        MessageBox.Show(denied, "تصدير التقرير",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                        return;
                    }
                    await new ExportService()
                        .ShowSaveDialogAndExportAsync(
                            SectionReportService.BuildDocument(data),
                            new[]
                            {
                                ExportFormat.Excel, ExportFormat.Pdf,
                                ExportFormat.Csv
                            },
                            owner: Window.GetWindow(content));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        "تعذر تصدير التقرير: " + ex.Message,
                        "تصدير التقرير", MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            };
            row.Children.Add(exportButton);

            if (!string.IsNullOrWhiteSpace(spec.Stamp))
            {
                var stamp = new TextBlock
                {
                    Text = spec.Stamp,
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 6)
                };
                stamp.SetResourceReference(
                    TextBlock.ForegroundProperty,
                    "UiDangerTextBrush");
                row.Children.Add(stamp);
            }

            border.Child = row;
            return border;
        }

        private static Button MakeButton(
            string text, string backgroundResource,
            AppPermission permission)
        {
            var button = new Button
            {
                Content = text,
                Height = 34,
                Padding = new Thickness(16, 0, 16, 0),
                Margin = new Thickness(0, 0, 10, 6),
                FontWeight = FontWeights.Bold,
                IsEnabled = PermissionService.CanCurrentUser(permission)
            };
            button.SetResourceReference(
                Control.BackgroundProperty, backgroundResource);
            button.SetResourceReference(
                Control.ForegroundProperty, "UiOnColorBrush");
            if (!button.IsEnabled)
            {
                button.ToolTip = PermissionService.DeniedMessage(
                    PermissionService.CurrentRole, permission);
            }
            return button;
        }

        /// <summary>
        /// التقاط جداول القسم المعرفة في الكتالوج من الشاشة
        /// الحية: جدول غير موجود أو بلا مصدر يظهر جدولًا
        /// فارغًا بنصه الصريح في التقرير، لا قسمًا غائبًا.
        /// </summary>
        public static SectionReportData Capture(
            FrameworkElement content, SectionReportSpec spec,
            Func<string?>? entityNameProvider = null)
        {
            var tables = new List<SectionReportTable>();
            foreach (var tableSpec in spec.Tables)
            {
                DataGrid? grid = FindGrid(content, tableSpec.GridName);
                tables.Add(grid == null
                    ? new SectionReportTable
                    {
                        Title = tableSpec.TableTitle,
                        Columns = Array.Empty<string>(),
                        Rows = Array.Empty<IReadOnlyList<string>>(),
                        SummableColumns = tableSpec.SummableColumns
                    }
                    : CaptureGrid(grid, tableSpec));
            }
            return new SectionReportData
            {
                SectionKey = spec.RouteKey,
                SectionTitle = spec.SectionTitle,
                ReportTitle = spec.ReportTitle,
                EntityName = entityNameProvider?.Invoke(),
                Stamp = spec.Stamp,
                Tables = tables,
                Notes = spec.Notes
            };
        }

        private static SectionReportTable CaptureGrid(
            DataGrid grid, SectionReportTableSpec spec)
        {
            var columns = grid.Columns
                .OrderBy(c => c.DisplayIndex)
                .ToList();
            var headers = columns
                .Select(c => c.Header?.ToString() ?? string.Empty)
                .ToList();
            var bindings = columns.Select(BindingOf).ToList();

            var rows = new List<IReadOnlyList<string>>();
            if (grid.ItemsSource is IEnumerable items)
            {
                foreach (object? item in items)
                {
                    if (item == null) continue;
                    var cells = new List<string>();
                    foreach (Binding? binding in bindings)
                        cells.Add(CellText(item, binding));
                    rows.Add(cells);
                }
            }
            return new SectionReportTable
            {
                Title = spec.TableTitle,
                Columns = headers,
                Rows = rows,
                SummableColumns = spec.SummableColumns
            };
        }

        /// <summary>ربط عمود الجدول: نصي/اختيار مباشرة،
        /// وقالب من أول TextBlock مربوط في قالبه.</summary>
        private static Binding? BindingOf(DataGridColumn column)
        {
            switch (column)
            {
                case DataGridBoundColumn bound:
                    return bound.Binding as Binding;
                case DataGridTemplateColumn template
                    when template.CellTemplate != null:
                    try
                    {
                        DependencyObject root =
                            template.CellTemplate.LoadContent();
                        TextBlock? text = FindDescendant<TextBlock>(root);
                        return text == null
                            ? null
                            : BindingOperations.GetBinding(
                                text, TextBlock.TextProperty);
                    }
                    catch
                    {
                        return null;
                    }
                default:
                    return null;
            }
        }

        /// <summary>
        /// قيمة خلية بصيغة عرضها في الشاشة: نفس الربط
        /// (مسار ومحوّل وصيغة) على عنصر وهمي ببيانات الصف.
        /// </summary>
        private static string CellText(object item, Binding? binding)
        {
            if (binding == null) return string.Empty;
            try
            {
                var dummy = new TextBlock { DataContext = item };
                BindingOperations.SetBinding(
                    dummy, TextBlock.TextProperty,
                    new Binding(binding.Path?.Path ?? string.Empty)
                    {
                        Converter = binding.Converter,
                        ConverterParameter = binding.ConverterParameter,
                        ConverterCulture = binding.ConverterCulture,
                        StringFormat = binding.StringFormat,
                        FallbackValue = binding.FallbackValue,
                        TargetNullValue = binding.TargetNullValue,
                        Mode = BindingMode.OneWay
                    });
                return dummy.Text ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static DataGrid? FindGrid(
            FrameworkElement content, string gridName)
        {
            if (content.FindName(gridName) is DataGrid named)
                return named;
            return FindDescendant<DataGrid>(content,
                g => string.Equals(g.Name, gridName,
                    StringComparison.Ordinal));
        }

        private static T? FindDescendant<T>(
            DependencyObject root, Func<T, bool>? match = null)
            where T : DependencyObject
        {
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child =
                    VisualTreeHelper.GetChild(root, i);
                if (child is T typed
                    && (match == null || match(typed)))
                    return typed;
                T? nested = FindDescendant(child, match);
                if (nested != null) return nested;
            }
            return null;
        }
    }
}
