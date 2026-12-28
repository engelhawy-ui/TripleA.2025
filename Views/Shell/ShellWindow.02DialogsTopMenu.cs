// تفكيك معماري فقط (partial/نقل نوع): الأسطر منقولة حرفيًا من ShellWindow.xaml.cs
// بلا تغيير سلوك أو أرقام أو واجهة؛ التبني الوحيد AppDialogs
// بدل نداء MessageBox المباشر (نفس النص والعنوان والزر والأيقونة).
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;
using SimpleAccountingAppNew.Views.Ui;

namespace SimpleAccountingAppNew.Views.Shell
{
    partial class ShellWindow
    {
        // ---------- الحوارات والإجراءات ----------

        private void OpenDialog(ShellRoute route)
        {
            // حوار واحد من نوعه: إعادة الطلب تركز القائم
            foreach (Window open in Application.Current.Windows)
            {
                if (open.Owner == this
                    && open.GetType().Name == DialogTypeName(route.Key)
                    && open.IsVisible)
                {
                    open.Activate();
                    return;
                }
            }
            Activate();
            Window dialog = ShellRouteFactory.CreateDialog(
                route, this, OpenHelpScreen,
                request => _ = NavigateHomeRouteAsync(request));
            dialog.ShowDialog();
            _ = RefreshHeaderBadgesAsync();
        }

        private static string DialogTypeName(string routeKey) => routeKey switch
        {
            ShellRoutes.GlobalSearch => nameof(GlobalSearchWindow),
            ShellRoutes.Help => nameof(HelpWindow),
            ShellRoutes.About => nameof(AboutWindow),
            ShellRoutes.MergeConflicts => nameof(MergeConflictsWindow),
            ShellRoutes.AiSettings => "AISettingsWindow",
            _ => string.Empty
        };

        private void OpenHelpScreen(string homeKey)
        {
            ShellRoute? route =
                ShellRouteRegistry.ByHomeKey(homeKey);
            if (route == null)
            {
                ShowArabicMessage(
                    "تعذر فتح هذه الشاشة من المساعدة.", "المساعدة");
                return;
            }
            _ = NavigateRouteAsync(route.Key);
        }

        private async Task RunActionAsync(ShellRoute route)
        {
            switch (route.Key)
            {
                case ShellRoutes.Logout:
                    await LogoutAsync();
                    break;
                case ShellRoutes.Exit:
                    await ExitAsync();
                    break;
                case ShellRoutes.Contact:
                    ContactOffice();
                    break;
                case ShellRoutes.UpdateCheck:
                    await CheckForUpdatesAsync();
                    break;
                case ShellRoutes.TrialCopy:
                    OpenTrialCopy();
                    break;
            }
        }

        private async Task LogoutAsync()
        {
            if (!SafeConfirm.Ask(this,
                    "هل أنت متأكد أنك تريد تسجيل الخروج؟",
                    "تأكيد تسجيل الخروج",
                    yesText: "نعم، تسجيل الخروج", noText: "لا، البقاء"))
                return;
            if (!await _leaveGuard.ConfirmLeaveAsync(
                    this, _navigation.CurrentContent,
                    _navigation.Current?.Title))
                return;

            // حفظ كامل قبل الخروج: إعدادات وحالة نافذة
            // وإفراغ WAL في ملف القاعدة نفسه، فلا يبقى
            // محتوى محفوظ خارج الملف عند إغلاق البرنامج.
            if (!SettingsManager.TrySaveSettings(out string? saveError))
            {
                ShowArabicMessage(
                    "تعذر حفظ الإعدادات قبل تسجيل الخروج: " +
                    (saveError ?? "خطأ غير معروف") +
                    "\nلم يتم تسجيل الخروج حتى لا يضيع شيء.",
                    "تسجيل الخروج");
                return;
            }
            WindowStateService.CaptureAndPersist(this);
            try
            {
                using var db = new AppDbContext();
                RawSqlGateway.Run(db,
                    "PRAGMA wal_checkpoint(TRUNCATE);");
            }
            catch (Exception ex)
            {
                App.LogException(ex, "LogoutCheckpoint");
                ShowArabicMessage(
                    "تعذر إتمام الحفظ الكامل لقاعدة البيانات " +
                    "قبل تسجيل الخروج. لم يتم تسجيل الخروج " +
                    "حتى لا يضيع شيء، حاول مرة أخرى.",
                    "تسجيل الخروج");
                return;
            }
            DeviceAudit.TryRecord(
                DeviceAuditCategory.Login,
                "Logout", "سجّل المستخدم الخروج");
            CurrentUser.LoggedInUser = null;
            _closingApproved = true;
            new LoginPage().Show();
            Close();
        }

        private async Task ExitAsync()
        {
            if (!await _leaveGuard.ConfirmLeaveAsync(
                    this, _navigation.CurrentContent,
                    _navigation.Current?.Title))
                return;
            if (SafeConfirm.Ask(this,
                    "هل أنت متأكد أنك تريد الخروج من البرنامج؟",
                    "تأكيد الخروج", yesText: "نعم، الخروج"))
            {
                _closingApproved = true;
                App.ShutdownApplication();
            }
        }

        private void ContactOffice()
        {
            // نافذة فورية ببيانات المكتب من الإعدادات؛ لا فتح
            // لبرنامج البريد إلا عند ضغط زر الإبلاغ داخلها
            ContactOfficeDialog.Show(this);
        }

        private async Task CheckForUpdatesAsync()
        {
            if (AppProfile.IsTrial)
            {
                ShowArabicMessage(
                    "فحص التحديثات غير متاح في النسخة التجريبية.",
                    "التحديثات");
                return;
            }
            var updateService = new UpdateService();
            try
            {
                var release = await updateService.CheckForUpdatesAsync();
                if (release == null)
                {
                    ShowArabicMessage(
                        "البرنامج محدث بالفعل إلى أحدث إصدار.",
                        "لا توجد تحديثات");
                    return;
                }
                if (!SafeConfirm.Ask(this,
                        $"يوجد إصدار جديد متاح: {release.TagName}\n\n{UpdateSignature.ProductionStatusText}\n\nهل تريد تحديث البرنامج الآن؟",
                        "تحديث متاح"))
                    return;

                var progressWindow = new UpdateProgressWindow { Owner = this };
                progressWindow.SetVersion(release.TagName);
                progressWindow.Show();
                bool success = await updateService.DownloadAndInstallUpdateAsync(
                    release,
                    (progress, downloaded, total, status) =>
                        progressWindow.UpdateProgress(
                            progress, downloaded, total, status));
                progressWindow.Close();
                if (success)
                {
                    _closingApproved = true;
                    Application.Current.Shutdown();
                }
                else if (string.IsNullOrEmpty(updateService.LastError))
                {
                    ShowArabicMessage(
                        "فشل تنزيل التحديث. يرجى المحاولة مرة أخرى.",
                        "التحديثات");
                }
            }
            catch (Exception ex)
            {
                App.LogException(ex, "ShellUpdateCheck");
                ArabicError.Show(this, "فحص التحديثات", ex, "التحديثات");
            }
        }

        private void OpenTrialCopy()
        {
            try
            {
                if (!AppProfile.IsTrial)
                {
                    TrialModeService.LaunchTrial();
                    ShowArabicMessage(
                        $"فتحت النسخة التجريبية المعزولة. الدخول: {TrialModeService.TrialUsername} / {TrialModeService.TrialPassword}",
                        "النسخة التجريبية");
                    return;
                }
                string? typed = Microsoft.VisualBasic.Interaction.InputBox(
                    "اكتب: مسح التجريبي\nسيُعاد تسمية مجلد التجربة ثم حذفه وإنشاء بيانات وهمية جديدة. بيانات المكتب لا تتأثر.",
                    "تصفير النسخة التجريبية", "");
                if (typed?.Trim() != "مسح التجريبي")
                    return;
                TrialModeService.LaunchTrial(reset: true);
                _closingApproved = true;
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                App.LogException(ex, "ShellTrialCopy");
                ArabicError.Show(this, "فتح النسخة التجريبية", ex,
                    "النسخة التجريبية");
            }
        }

        // ---------- القائمة العلوية والترويسة ----------

        private void BuildTopMenu()
        {
            TopMenu.Items.Add(MakeMenu("البرنامج", new object[]
            {
                MenuRoute(ShellRoutes.About),
                MenuVersion(),
                MenuRoute(ShellRoutes.UpdateCheck),
                MenuRoute(ShellRoutes.TrialCopy),
                MenuSeparator(),
                MenuRoute(ShellRoutes.Logout),
                MenuRoute(ShellRoutes.Exit),
            }));
            // خلف/أمام/Home أزرار واضحة في شريط القائمة
            // العلوية نفسه (ShellWindow.xaml)، لا بنود داخل
            // قائمة «عرض» هنا.
            TopMenu.Items.Add(MakeMenu("عرض", new object[]
            {
                MenuAction("طي القائمة الجانبية أو توسيعها",
                    () => Sidebar.SetCollapsed(!Sidebar.IsCollapsed)),
                MenuSeparator(),
                MenuAction("☀️ الوضع الفاتح",
                    () => ThemeService.SetMode(AppThemeMode.Light)),
                MenuAction("🌙 الوضع الداكن",
                    () => ThemeService.SetMode(AppThemeMode.Dark)),
                MenuAction("🖥️ المظهر حسب النظام",
                    () => ThemeService.SetMode(AppThemeMode.System)),
                MenuSeparator(),
                MenuRoute(ShellRoutes.Notifications),
                MenuRoute(ShellRoutes.Todo),
                MenuRoute(ShellRoutes.Dashboard),
            }));
            TopMenu.Items.Add(MakeMenu("أدوات", new object[]
            {
                MenuRoute(ShellRoutes.GlobalSearch, "بحث شامل (Ctrl+K)"),
                MenuQuickAdd(),
                MenuSeparator(),
                MenuRoute(ShellRoutes.Backup),
                MenuRoute(ShellRoutes.AiChat),
                MenuRoute(ShellRoutes.AutoCadImport),
            }));
            TopMenu.Items.Add(MakeMenu("مساعدة", new object[]
            {
                MenuRoute(ShellRoutes.Help),
                MenuRoute(ShellRoutes.Contact),
                MenuRoute(ShellRoutes.About),
            }));

            // تعارضات المزامنة بند علوي جنب «مساعدة» بقرار
            // الباشمهندس، لا زر في الترويسة تحتها. الإظهار
            // بصلاحية ManageSettings والعدد في نص البند،
            // ويُحدَّثان في RefreshHeaderBadgesAsync.
            _syncConflictsMenuItem = new MenuItem
            {
                Header = TopMenuHeader(SyncConflictsMenuHeader(null)),
                Style = (Style)FindResource("ShellTopMenuItemStyle"),
                Visibility = PermissionService.CanCurrentUser(
                        AppPermission.ManageSettings)
                    ? Visibility.Visible : Visibility.Collapsed,
                ToolTip = "لا تعارضات مزامنة الآن؛ يفتح إعدادات المزامنة"
            };
            AutomationProperties.SetAutomationId(
                _syncConflictsMenuItem, "ShellSyncConflicts");
            AutomationProperties.SetName(
                _syncConflictsMenuItem, "تعارضات المزامنة");
            _syncConflictsMenuItem.Click += SyncConflicts_Click;
            TopMenu.Items.Add(_syncConflictsMenuItem);

            var themeItem = new MenuItem
            {
                Header = TopMenuHeader(ThemeService.IsDark ? "☀️ فاتح" : "🌙 داكن"),
                Style = (Style)FindResource("ShellTopMenuItemStyle"),
                ToolTip = "تبديل الوضع الفاتح والداكن لراحة العين"
            };
            AutomationProperties.SetAutomationId(themeItem, "ShellThemeToggle");
            AutomationProperties.SetName(themeItem, "تبديل المظهر");
            themeItem.Click += (_, _) => ThemeService.Toggle();
            _themeMenuItem = themeItem;
            // العنوان يتبع الثيم الفعلي مهما كان مصدر التبديل
            // (الزرار نفسه أو بنود «عرض» أو تغير مظهر النظام)،
            // ويُلغى الاشتراك عند إغلاق النافذة.
            ThemeService.ThemeChanged += OnThemeChangedForMenu;
            TopMenu.Items.Add(themeItem);
        }

        private void OnThemeChangedForMenu(object? sender, EventArgs e)
        {
            if (_themeMenuItem?.Header is TextBlock themeText)
                themeText.Text =
                    ThemeService.IsDark ? "☀️ فاتح" : "🌙 داكن";
        }

        internal static string SyncConflictsMenuHeader(int? conflicts) =>
            conflicts is > 0
                ? $"🔀 تعارضات المزامنة ({conflicts})"
                : "🔀 تعارضات المزامنة";

        // عنوان قائمة علوية على الكحلي: نص صريح بلون
        // «على اللون» لأن النمط الضمني لـTextBlock يدهن
        // UiText (أسمر في الفاتح) فوق الكحلي فيختفي.
        private TextBlock TopMenuHeader(string text)
        {
            var block = new TextBlock { Text = text };
            block.SetResourceReference(
                TextBlock.ForegroundProperty, "ShellSidebarTextBrush");
            return block;
        }

        private MenuItem MakeMenu(string header, IEnumerable<object> items)
        {
            var menu = new MenuItem
            {
                Header = TopMenuHeader(header),
                Style = (Style)FindResource("ShellTopMenuItemStyle")
            };
            AutomationProperties.SetName(menu, header);
            foreach (object item in items)
                menu.Items.Add(item);
            return menu;
        }

        private MenuItem MenuRoute(string routeKey, string? titleOverride = null)
        {
            ShellRoute route = ShellRouteRegistry.Find(routeKey)!;
            bool allowed = ShellRouteRegistry.CanAccess(
                PermissionService.CurrentRole, route);
            var item = new MenuItem
            {
                Header = titleOverride ?? route.Title,
                IsEnabled = allowed,
                ToolTip = allowed
                    ? route.Title
                    : ShellRouteRegistry.DeniedReason(
                        PermissionService.CurrentRole, route)
            };
            ToolTipService.SetShowOnDisabled(item, true);
            AutomationProperties.SetAutomationId(
                item, "ShellMenu_" + route.Key);
            AutomationProperties.SetName(item, route.Title);
            item.Click += (_, _) => _ = NavigateRouteAsync(route.Key);
            return item;
        }

        private MenuItem MenuAction(
            string title, Action action, Func<bool>? enabled = null)
        {
            var item = new MenuItem
            {
                Header = title,
                IsEnabled = enabled?.Invoke() ?? true,
                ToolTip = title
            };
            ToolTipService.SetShowOnDisabled(item, true);
            AutomationProperties.SetName(item, title);
            item.Click += (_, _) => action();
            return item;
        }

        private MenuItem MenuVersion()
        {
            var item = new MenuItem
            {
                Header = $"الإصدار الحالي: {CurrentVersionText()}",
                ToolTip = "حول البرنامج"
            };
            AutomationProperties.SetName(item, "الإصدار الحالي");
            item.Click += (_, _) =>
                _ = NavigateRouteAsync(ShellRoutes.About);
            return item;
        }

        private MenuItem MenuQuickAdd()
        {
            var menu = new MenuItem { Header = "إضافة سريعة" };
            AutomationProperties.SetName(menu, "إضافة سريعة");
            foreach (MenuItem item in QuickAddItems())
                menu.Items.Add(item);
            menu.IsEnabled = menu.Items.Count > 0;
            if (!menu.IsEnabled)
            {
                menu.ToolTip =
                    "لا إجراءات سريعة متاحة بدورك الحالي.";
                ToolTipService.SetShowOnDisabled(menu, true);
            }
            return menu;
        }

        private static Separator MenuSeparator() => new();
    }
}
