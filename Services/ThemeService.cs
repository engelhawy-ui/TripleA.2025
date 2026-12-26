using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace SimpleAccountingAppNew.Services
{
    public enum AppThemeMode { Light, Dark, System }

    /// <summary>
    /// الوضع الفاتح/الداكن: يبدّل ألوان فرش الموارد المشتركة نفسها
    /// فتتحدث Shell والصفحات المستضافة والحوارات فورًا دون إعادة بناء.
    /// اختيار المستخدم محفوظ في ملف صغير داخل ملف تعريف البرنامج.
    /// </summary>
    public static class ThemeService
    {
        private static string PreferencePath =>
            AppProfile.RoamingPath("SimpleAccountingAppNew", "theme.txt");

        public static AppThemeMode Mode { get; private set; } = AppThemeMode.System;
        public static bool IsDark { get; private set; }
        public static event EventHandler? ThemeChanged;

        public static AppThemeMode Parse(string? text) => text?.Trim().ToLowerInvariant() switch
        {
            "dark" => AppThemeMode.Dark,
            "light" => AppThemeMode.Light,
            _ => AppThemeMode.System,
        };

        public static bool ResolveDark(AppThemeMode mode, bool systemDark) => mode switch
        {
            AppThemeMode.Dark => true,
            AppThemeMode.Light => false,
            _ => systemDark,
        };

        public static bool SystemPrefersDark()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
            }
            catch { return false; }
        }

        public static void LoadAndApply()
        {
            try
            {
                if (File.Exists(PreferencePath))
                    Mode = Parse(File.ReadAllText(PreferencePath));
            }
            catch { Mode = AppThemeMode.System; }
            Apply();
        }

        public static void SetMode(AppThemeMode mode)
        {
            Mode = mode;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PreferencePath)!);
                File.WriteAllText(PreferencePath, mode.ToString().ToLowerInvariant());
            }
            catch { /* الحفظ فشل: يبقى الاختيار لهذه الجلسة */ }
            Apply();
        }

        public static void Toggle() =>
            SetMode(IsDark ? AppThemeMode.Light : AppThemeMode.Dark);

        public static void Apply()
        {
            IsDark = ResolveDark(Mode, SystemPrefersDark());
            var palette = IsDark ? DarkPalette : LightPalette;
            if (Application.Current?.Resources is { } resources)
            {
                foreach (var (key, hex) in palette)
                {
                    if (FindBrush(resources, key) is { } brush && !brush.IsFrozen)
                        brush.Color = (Color)ColorConverter.ConvertFromString(hex);
                }
            }
            ThemeChanged?.Invoke(null, EventArgs.Empty);
        }

        private static SolidColorBrush? FindBrush(ResourceDictionary dict, string key)
        {
            if (dict.Contains(key) && dict[key] is SolidColorBrush b) return b;
            foreach (var merged in dict.MergedDictionaries)
                if (FindBrush(merged, key) is { } found) return found;
            return null;
        }

        // سطح الداكن ليس أبيض صارخًا ولا أسود صارخًا: راحة عين وقراءة واضحة.
        public static readonly IReadOnlyDictionary<string, string> DarkPalette =
            new Dictionary<string, string>
            {
                ["ShellContentBackgroundBrush"] = "#0E1622",
                ["ShellSurfaceBrush"] = "#16222F",
                ["ShellBorderBrush"] = "#2A3A4D",
                ["ShellTextBrush"] = "#E6EEF7",
                ["ShellTextSecondaryBrush"] = "#A8B8CC",
                ["ShellPrimarySoftBrush"] = "#17324F",
                ["ShellAttentionSoftBrush"] = "#3A2E14",
                ["ShellNavyBrush"] = "#081A2E",
                ["ShellNavyDeepBrush"] = "#051221",
                ["ShellNavyHoverBrush"] = "#102C4A",
                ["LightGrayBackground"] = "#16222F",
                ["PrimaryBackgroundColor"] = "#0E1622",
                ["SecondaryBackgroundColor"] = "#16222F",
                ["DarkTextColor"] = "#E6EEF7",
                ["LightTextColor"] = "#A8B8CC",
                ["BorderColor"] = "#2A3A4D",
            };

        public static readonly IReadOnlyDictionary<string, string> LightPalette =
            new Dictionary<string, string>
            {
                ["ShellContentBackgroundBrush"] = "#F4F7FB",
                ["ShellSurfaceBrush"] = "#FFFFFF",
                ["ShellBorderBrush"] = "#DCE5F0",
                ["ShellTextBrush"] = "#10233B",
                ["ShellTextSecondaryBrush"] = "#5B6B7F",
                ["ShellPrimarySoftBrush"] = "#E8F1FC",
                ["ShellAttentionSoftBrush"] = "#FDF3DC",
                ["ShellNavyBrush"] = "#0A2540",
                ["ShellNavyDeepBrush"] = "#071A30",
                ["ShellNavyHoverBrush"] = "#12365E",
                ["LightGrayBackground"] = "#F0F0F0",
                ["PrimaryBackgroundColor"] = "#F8F8F8",
                ["SecondaryBackgroundColor"] = "#FFFFFF",
                ["DarkTextColor"] = "#333333",
                ["LightTextColor"] = "#666666",
                ["BorderColor"] = "#DDDDDD",
            };
    }
}
