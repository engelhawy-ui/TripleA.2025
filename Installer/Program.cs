using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace TripleASetup;

// TRIPLE.A installer — replicates the v02.16.06 installer (Arabic RTL WPF,
// self-contained single file, payload.zip embedded, per-user install to
// %LocalAppData%\Programs\TRIPLE.A, DB/settings in TripleA_UserData untouched).
internal static class Program
{
    private const string VersionDisplay = "v02.18.13";

    // PID of the app's verified-installer launcher process, passed
    // as --update-launcher-pid=N. That process runs from the
    // installed TRIPLE.A.exe and waits holding the installer file;
    // counting it as "the app is running" made full auto-update
    // refuse itself. It is excluded from the running check, and
    // its locked files are renamed aside during extraction.
    private static int _updateLauncherPid;

    [STAThread]
    private static void Main(string[] args)
    {
        foreach (string arg in args)
        {
            const string prefix = "--update-launcher-pid=";
            if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(arg.Substring(prefix.Length), out int pid))
                _updateLauncherPid = pid;
        }
        try
        {
            var app = new Application();
            app.Run(new SetupWindow());
        }
        catch (Exception ex)
        {
            // Never die silently: name the failure and leave a log beside %TEMP%.
            try
            {
                File.WriteAllText(
                    Path.Combine(Path.GetTempPath(), "TRIPLE.A-Setup-error.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine + ex);
            }
            catch { }
            MessageBox.Show(
                "تعذّر بدء مثبّت TRIPLE.A:\n" + ex.Message +
                "\n\nالتفاصيل في: " + Path.Combine(Path.GetTempPath(), "TRIPLE.A-Setup-error.log"),
                "TRIPLE.A Setup", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private sealed class SetupWindow : Window
    {
        private readonly string _installDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "TRIPLE.A");
        private readonly TextBlock _status;
        private readonly CheckBox _launchAfter;
        private readonly Button _installButton;
        private readonly ProgressBar _progress;

        public SetupWindow()
        {
            Title = $"تثبيت TRIPLE.A {VersionDisplay}";
            Width = 520;
            Height = 400;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FlowDirection = FlowDirection.RightToLeft;
            FontFamily = new FontFamily("Segoe UI");
            Background = Brushes.White;

            var panel = new StackPanel { Margin = new Thickness(28) };

            panel.Children.Add(new TextBlock
            {
                Text = "TRIPLE.A",
                FontSize = 30,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x1F, 0x4E, 0x79)),
            });
            panel.Children.Add(new TextBlock
            {
                Text = "مكتب تريبل إيه للاستشارات الهندسية",
                FontSize = 14,
                Margin = new Thickness(0, 2, 0, 0),
            });
            panel.Children.Add(new TextBlock
            {
                Text = $"الإصدار {VersionDisplay}",
                FontSize = 14,
                Margin = new Thickness(0, 10, 0, 0),
            });
            panel.Children.Add(new TextBlock
            {
                Text = "سيُثبَّت البرنامج في:",
                Margin = new Thickness(0, 14, 0, 2),
            });
            panel.Children.Add(new TextBox
            {
                Text = _installDir,
                IsReadOnly = true,
                FlowDirection = FlowDirection.LeftToRight,
                TextAlignment = TextAlignment.Left,
            });
            panel.Children.Add(new TextBlock
            {
                Text = "بياناتك وقاعدة بياناتك وإعداداتك لن تُمس، والتثبيت فوق نسخة قائمة يحدّثها فقط.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 12, 0, 0),
            });

            _launchAfter = new CheckBox
            {
                Content = "تشغيل البرنامج بعد التثبيت",
                IsChecked = true,
                Margin = new Thickness(0, 14, 0, 0),
            };
            panel.Children.Add(_launchAfter);

            _progress = new ProgressBar
            {
                Height = 14,
                Minimum = 0,
                Maximum = 100,
                Margin = new Thickness(0, 16, 0, 0),
                Visibility = Visibility.Hidden,
            };
            panel.Children.Add(_progress);

            _status = new TextBlock
            {
                Text = "جاهز للتثبيت.",
                Margin = new Thickness(0, 8, 0, 0),
                TextWrapping = TextWrapping.Wrap,
            };
            panel.Children.Add(_status);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 18, 0, 0),
            };
            _installButton = new Button
            {
                Content = "تثبيت",
                Width = 110,
                Height = 34,
                FontWeight = FontWeights.Bold,
            };
            _installButton.Click += async (_, _) => await InstallAsync();
            var closeButton = new Button
            {
                Content = "إغلاق",
                Width = 110,
                Height = 34,
                Margin = new Thickness(10, 0, 0, 0),
            };
            closeButton.Click += (_, _) => Close();
            buttons.Children.Add(_installButton);
            buttons.Children.Add(closeButton);
            panel.Children.Add(buttons);

            Content = panel;
        }

        private async Task InstallAsync()
        {
            _installButton.IsEnabled = false;
            try
            {
                // Never overwrite a running copy: locked files would leave a
                // half-updated mix. Ask the user to close it first.
                // The update launcher process is not the app: it only
                // waits for this installer, and its locked files are
                // renamed aside below instead of overwritten.
                if (Process.GetProcessesByName("TRIPLE.A")
                        .Any(p => p.Id != _updateLauncherPid))
                {
                    _status.Text = "البرنامج يعمل الآن. أغلقه أولًا ثم اضغط «تثبيت» مرة أخرى.";
                    _installButton.IsEnabled = true;
                    return;
                }

                _progress.Visibility = Visibility.Visible;
                _status.Text = "جارٍ التثبيت... ";
                var progress = new Progress<int>(p => _progress.Value = p);
                await Task.Run(() => ExtractPayload(progress));
                CleanupPreviousInstalls();
                CreateShortcuts();
                RegisterUninstall();
                _progress.Value = 100;
                _status.Text = "اكتمل التثبيت بنجاح ";
                _installButton.Content = "تم";
                if (_launchAfter.IsChecked == true)
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = Path.Combine(_installDir, "TRIPLE.A.exe"),
                        WorkingDirectory = _installDir,
                        UseShellExecute = true,
                    });
                }
            }
            catch (Exception ex)
            {
                _status.Text = "فشل التثبيت: " + ex.Message;
                MessageBox.Show("فشل التثبيت:\n" + ex.Message, "TRIPLE.A Setup",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                _installButton.IsEnabled = true;
            }
        }

        private void ExtractPayload(IProgress<int> progress)
        {
            using Stream? stream = Assembly.GetExecutingAssembly()
                .GetManifestResourceStream("payload.zip");
            if (stream == null)
                throw new InvalidOperationException("حزمة التثبيت غير موجودة داخل المثبّت.");

            Directory.CreateDirectory(_installDir);
            string root = Path.GetFullPath(_installDir);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            int done = 0;
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string destination = Path.GetFullPath(Path.Combine(root, entry.FullName));
                if (!destination.StartsWith(root + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase) && destination != root)
                    throw new InvalidOperationException("مسار غير آمن داخل الحزمة: " + entry.FullName);
                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                {
                    Directory.CreateDirectory(destination);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    ExtractEntry(entry, destination);
                }
                done++;
                progress.Report((int)(done * 100L / Math.Max(1, archive.Entries.Count)));
            }
        }


        // Extract one file, renaming a locked existing file aside
        // (renaming a loaded exe/dll is allowed on Windows, writing
        // over it is not). The renamed ".old-<8 hex>" leftover is
        // deleted at once when possible, otherwise by the app's
        // stale-artifact cleanup on a later update check.
        private static void ExtractEntry(ZipArchiveEntry entry, string destination)
        {
            try
            {
                entry.ExtractToFile(destination, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException
                or UnauthorizedAccessException)
            {
                if (!File.Exists(destination)) throw;
            }
            string aside = destination + ".old-"
                + Guid.NewGuid().ToString("N").Substring(0, 8);
            File.Move(destination, aside);
            try
            {
                entry.ExtractToFile(destination, overwrite: false);
            }
            catch
            {
                // Restore the original rather than leave a hole.
                try
                {
                    if (File.Exists(destination)) File.Delete(destination);
                    File.Move(aside, destination);
                }
                catch { }
                throw;
            }
            try { File.Delete(aside); } catch { /* still loaded; cleaned later */ }
        }

        // One install, one shortcut: older builds (Inno per-machine in
        // Program Files + this per-user installer) left two desktop icons
        // and two uninstall entries. Remove old TRIPLE.A shortcuts from
        // user+common desktop/start-menu, old program folders in known
        // locations, and duplicate uninstall registrations — never the
        // database/settings, which live outside install folders.
        private void CleanupPreviousInstalls()
        {
            string[] shortcutRoots =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            };
            foreach (string root in shortcutRoots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                foreach (string link in Directory.EnumerateFiles(root, "*.lnk",
                             SearchOption.AllDirectories))
                {
                    string name = Path.GetFileNameWithoutExtension(link);
                    bool ours = name.Equals("TRIPLE.A", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("TRIPLE A", StringComparison.OrdinalIgnoreCase)
                        || ShortcutTarget(link).EndsWith("\\TRIPLE.A.exe",
                               StringComparison.OrdinalIgnoreCase);
                    if (!ours) continue;
                    try { File.Delete(link); } catch { /* common folders may need admin */ }
                }
            }

            string[] oldDirs =
            {
                Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.ProgramFiles), "TRIPLE.A"),
                Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.ProgramFilesX86), "TRIPLE.A"),
            };
            foreach (string dir in oldDirs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.Equals(dir, _installDir, StringComparison.OrdinalIgnoreCase)) continue;
                if (!File.Exists(Path.Combine(dir, "TRIPLE.A.exe"))) continue;
                try { Directory.Delete(dir, recursive: true); }
                catch { /* needs admin; shortcut/registry cleanup still applies */ }
            }

            foreach (RegistryKey hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                try
                {
                    using RegistryKey? uninstall = hive.OpenSubKey(
                        @"Software\Microsoft\Windows\CurrentVersion\Uninstall", writable: true);
                    if (uninstall == null) continue;
                    foreach (string sub in uninstall.GetSubKeyNames())
                    {
                        using RegistryKey? entry = uninstall.OpenSubKey(sub);
                        string display = entry?.GetValue("DisplayName")?.ToString() ?? "";
                        if (sub.StartsWith("TRIPLE.A", StringComparison.OrdinalIgnoreCase)
                            || sub.Contains("8F3E9A2D-5C7B-4E8F-9A1B-2C3D4E5F6A7B",
                                   StringComparison.OrdinalIgnoreCase)
                            || display.Equals("TRIPLE.A", StringComparison.OrdinalIgnoreCase))
                        {
                            try { uninstall.DeleteSubKeyTree(sub); } catch { }
                        }
                    }
                }
                catch { /* HKLM may need admin */ }
            }
        }

        private static string ShortcutTarget(string link)
        {
            try
            {
                // .lnk stores target path as UTF-16 text; enough to identify ours
                string text = System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(link));
                int i = text.IndexOf("TRIPLE.A.exe", StringComparison.OrdinalIgnoreCase);
                return i >= 0 ? "\\TRIPLE.A.exe" : string.Empty;
            }
            catch { return string.Empty; }
        }

        private void CreateShortcuts()
        {
            string exe = Path.Combine(_installDir, "TRIPLE.A.exe");
            string[] folders =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            };
            foreach (string folder in folders)
            {
                if (string.IsNullOrEmpty(folder)) continue;
                string link = Path.Combine(folder, "TRIPLE.A.lnk");
                string script =
                    "$s=(New-Object -ComObject WScript.Shell).CreateShortcut('" + link + "');" +
                    "$s.TargetPath='" + exe + "';" +
                    "$s.WorkingDirectory='" + _installDir + "';" +
                    "$s.IconLocation='" + exe + ",0';" +
                    "$s.Description='TRIPLE.A " + VersionDisplay + "';$s.Save()";
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"" + script + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                using Process? p = Process.Start(psi);
                p?.WaitForExit(30_000);
            }
        }

        private void RegisterUninstall()
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\TRIPLE.A");
            key.SetValue("DisplayName", "TRIPLE.A");
            key.SetValue("DisplayVersion", VersionDisplay);
            key.SetValue("Publisher", "Triple A Engineering Consultancy");
            key.SetValue("InstallLocation", _installDir);
            key.SetValue("DisplayIcon", Path.Combine(_installDir, "TRIPLE.A.exe"));
            key.SetValue("UninstallString", "cmd /c rmdir /s /q \"" + _installDir + "\"");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
    }
}
