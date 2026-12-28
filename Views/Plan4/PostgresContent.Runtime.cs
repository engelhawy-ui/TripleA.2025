// خطة 4 مهمتا 61 و63: قسم المزوّد الفعلي في صفحة PostgreSQL.
// القاعدة الأساسية، سرّ بيئة/جهاز DPAPI لا يُعرض، مؤشر
// حالة من فحص اتصال حقيقي، وتنفيذ ترحيل COPY محجوب ببوابات:
// إعداد محفوظ + فحص ناجح + تدقيق نموذج بلا موانع + تأكيد بكتابة
// اسم قاعدة الهدف. الاستيراد من SQLite القديمة فقط.
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SimpleAccountingAppNew.Services.Plan4.Postgres;

namespace SimpleAccountingAppNew.Views.Plan4
{
    public partial class PostgresContent
    {
        private PostgresDeviceSettings _pgSettings =
            PostgresDeviceSettings.Disabled;
        private PostgresStatus? _pgStatus;
        private bool _pgBusy;

        private void PostgresContent_Loaded(
            object sender, RoutedEventArgs e)
        {
            try
            {
                _pgSettings = PostgresDeviceSettingsStore.LoadEffective();
            }
            catch (Exception ex)
            {
                _pgSettings = PostgresDeviceSettings.Disabled;
                PgStatusText.Text = ex.Message;
            }
            PgHostBox.Text = _pgSettings.Host;
            PgPortBox.Text = _pgSettings.Port.ToString(
                CultureInfo.InvariantCulture);
            PgDatabaseBox.Text = _pgSettings.Database;
            PgUsernameBox.Text = _pgSettings.Username;
            PgSearchPathBox.Text = _pgSettings.SearchPath
                                   ?? "triplea";
            PgRootCertBox.Text =
                _pgSettings.RootCertificatePath ?? "";
            PgEnabledBox.IsChecked = _pgSettings.Enabled;
            foreach (ComboBoxItem item in PgSslModeBox.Items)
            {
                if (string.Equals(
                        item.Content?.ToString(),
                        _pgSettings.SslMode.ToString(),
                        StringComparison.Ordinal))
                    PgSslModeBox.SelectedItem = item;
            }
            SetPgStatus(new PostgresStatus(
                _pgSettings.Enabled
                    ? PostgresStatusState.NotConfigured
                    : PostgresStatusState.Disabled,
                _pgSettings.Enabled
                    ? "PostgreSQL مفعَّل في إعداد هذا الجهاز؛ "
                      + "افحص الاتصال قبل أي تنفيذ."
                      + (PostgresDeviceSecretStore.HasSecret()
                          ? " سرّ الجهاز محفوظ بـDPAPI."
                          : " سرّ الجهاز غير محفوظ بعد.")
                    : "PostgreSQL معطَّلة صراحة وهي القاعدة "
                      + "الأساسية؛ التشغيل مرفوض."));
            UpdateExecuteGate();
        }

        private PostgresDeviceSettings ReadPgSettingsFromUi()
        {
            var port = int.TryParse(
                PgPortBox.Text.Trim(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var parsed)
                ? parsed : 0;
            var sslText = (PgSslModeBox.SelectedItem as ComboBoxItem)
                ?.Content?.ToString();
            var ssl = Enum.TryParse<PgSslModePlan>(
                sslText, out var parsedSsl)
                ? parsedSsl : PgSslModePlan.VerifyFull;
            return new PostgresDeviceSettings(
                Enabled: PgEnabledBox.IsChecked == true,
                Host: PgHostBox.Text.Trim(),
                Port: port,
                Database: PgDatabaseBox.Text.Trim(),
                Username: PgUsernameBox.Text.Trim(),
                SslMode: ssl,
                SearchPath: NullIfBlank(PgSearchPathBox.Text),
                RootCertificatePath:
                    NullIfBlank(PgRootCertBox.Text));
        }

        private void PgSaveSettings_Click(
            object sender, RoutedEventArgs e)
        {
            try
            {
                var settings = ReadPgSettingsFromUi();
                if (settings.Enabled)
                {
                    var errors = settings.Validate();
                    if (errors.Count > 0)
                    {
                        SetPgStatus(new PostgresStatus(
                            PostgresStatusState.NotConfigured,
                            "لم يُحفظ الإعداد: "
                            + string.Join("؛ ", errors)));
                        return;
                    }
                }
                PostgresDeviceSettingsStore.Save(settings);
                _pgSettings = settings;
                var secretSaved = false;
                if (PgSecretBox.Password.Length > 0)
                {
                    PostgresDeviceSecretStore.Save(PgSecretBox.Password);
                    PgSecretBox.Clear();
                    secretSaved = true;
                }
                _pgStatus = null;
                SetPgStatus(new PostgresStatus(
                    settings.Enabled
                        ? PostgresStatusState.NotConfigured
                        : PostgresStatusState.Disabled,
                    settings.Enabled
                        ? "حُفظ إعداد PostgreSQL"
                          + (secretSaved
                              ? " وسرّ الجهاز بـDPAPI"
                              : PostgresDeviceSecretStore.HasSecret()
                                  ? " وسرّ الجهاز المحفوظ سابقًا كما هو"
                                  : " — وسرّ الجهاز غير محفوظ بعد")
                          + "؛ افحص الاتصال الآن."
                        : "حُفظ الإعداد معطَّلًا؛ التشغيل سيُرفض "
                          + "حتى تفعيل PostgreSQL."));
            }
            catch (Exception ex)
            {
                SetPgStatus(new PostgresStatus(
                    PostgresStatusState.NotConfigured, ex.Message));
            }
            UpdateExecuteGate();
        }

        private void PgClearSecret_Click(
            object sender, RoutedEventArgs e)
        {
            PostgresDeviceSecretStore.Clear();
            PgSecretBox.Clear();
            _pgStatus = null;
            SetPgStatus(new PostgresStatus(
                PostgresStatusState.NotConfigured,
                "حُذف سرّ PostgreSQL من هذا الجهاز؛ لا اتصال "
                + "ولا تنفيذ حتى يُحفظ سرّ جديد."));
            UpdateExecuteGate();
        }

        private async void PgTest_Click(
            object sender, RoutedEventArgs e)
        {
            if (_pgBusy) return;
            _pgBusy = true;
            UpdateExecuteGate();
            try
            {
                var settings = ReadPgSettingsFromUi();
                var secret = PgSecretBox.Password.Length > 0
                    ? PgSecretBox.Password
                    : PostgresDeviceSecretStore.TryLoadEffective();
                var status = await PostgresRuntimeProvider
                    .CheckStatusAsync(settings, secret);
                SetPgStatus(status);
            }
            catch (Exception ex)
            {
                SetPgStatus(new PostgresStatus(
                    PostgresStatusState.Unreachable, ex.Message));
            }
            finally
            {
                _pgBusy = false;
                Recalculate();
                UpdateExecuteGate();
            }
        }

        private async void ExecuteMigration_Click(
            object sender, RoutedEventArgs e)
        {
            if (_pgBusy) return;
            if (_tables is null || _tables.Count == 0)
            {
                PgMigrationText.Text =
                    "لا وصف جداول من النموذج الحقيقي؛ التنفيذ محجوب.";
                return;
            }
            if (!TryReadOptions(out var planOptions, out var tolerance,
                    out var optionError))
            {
                PgMigrationText.Text = optionError;
                return;
            }

            _pgBusy = true;
            UpdateExecuteGate();
            try
            {
                var settings = ReadPgSettingsFromUi();
                var secret = PostgresDeviceSecretStore.TryLoadEffective();
                if (string.IsNullOrEmpty(secret))
                {
                    PgMigrationText.Text =
                        "سرّ الجهاز غير محفوظ بـDPAPI؛ احفظه أولًا.";
                    return;
                }
                var attachmentSource = NullIfBlank(
                    PgAttachmentSourceBox.Text);
                var attachmentTarget = NullIfBlank(
                    PgAttachmentTargetBox.Text);
                var options = new PostgresMigrationOptions(
                    SourceSqlitePath:
                        SimpleAccountingAppNew.DataMigration
                            .GetDatabasePath(),
                    Settings: settings,
                    Secret: secret,
                    Tables: _tables,
                    ConfirmDatabaseName: PgConfirmBox.Text.Trim(),
                    BatchSize: planOptions.BatchSize,
                    MoneyTolerance: tolerance,
                    AttachmentSourceRoot: attachmentSource,
                    AttachmentTargetRoot: attachmentTarget,
                    ExistingEfSchema: true);
                var progress = new Progress<PgCopyProgress>(p =>
                    PgMigrationText.Text =
                        $"ينسخ {p.Table}: {p.RowsCopiedInTable} صفًا "
                        + $"في الجدول، {p.RowsCopiedTotal} إجمالًا، "
                        + $"جداول مكتملة {p.TablesCompleted}/"
                        + $"{p.TablesTotal}.");
                PgMigrationText.Text =
                    "بدأ الترحيل: لقطة SQLite للقراءة فقط وCOPY "
                    + "بيانات فقط إلى مخطط EF الفارغ في triplea، "
                    + "والمطابقة قبل الالتزام.";
                var result = await Task.Run(() =>
                    PostgresMigrationExecutor.ExecuteAsync(
                        options, progress));
                _copyResult = result.Copy;
                _sourceSnapshots = result.Copy.Tables
                    .Select(t => t.SourceSnapshot).ToList();
                _targetSnapshots = result.Copy.Tables
                    .Select(t => t.TargetSnapshot!).ToList();
                PgMigrationText.Text =
                    $"اكتمل الترحيل والتزم: {result.Copy.TotalRows} "
                    + $"صفًا في {result.OrderedTables.Count} جدولًا "
                    + "بترتيب FK، والمطابقة كاملة، وsequences على "
                    + $"MAX. المرفقات: نُسخ "
                    + $"{result.Attachments.FilesCopied} وتُخطي "
                    + $"{result.Attachments.FilesSkippedIdentical} "
                    + "مطابقًا. PostgreSQL هي الأساسية على "
                    + "السيرفر المُدار.";
                Recalculate();
            }
            catch (Exception ex)
            {
                PgMigrationText.Text =
                    "توقف الترحيل ولم يُلتزم بهدف نصف منسوخ: "
                    + PgConnectionStringSafety.Redact(ex.Message);
            }
            finally
            {
                _pgBusy = false;
                PgConfirmBox.Clear();
                UpdateExecuteGate();
            }
        }

        private void PgGateInput_Changed(
            object sender, RoutedEventArgs e) => UpdateExecuteGate();

        private static string? NullIfBlank(string text) =>
            string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        private void SetPgStatus(PostgresStatus status)
        {
            _pgStatus = status;
            PgStatusText.Text = status.ArabicMessage
                + (status.ServerVersion is null
                    ? "" : $" إصدار الخادم {status.ServerVersion}.")
                + (status.LatencyMilliseconds is null
                    ? "" : $" زمن الفحص {status.LatencyMilliseconds}ms.");
            var brushKey = status.State switch
            {
                PostgresStatusState.Ready => "UiSuccessBrush",
                PostgresStatusState.Disabled => "UiTextMutedBrush",
                PostgresStatusState.NotConfigured => "UiWarningBrush",
                _ => "UiDangerBrush"
            };
            if (TryFindResource(brushKey) is Brush brush)
                PgStatusDot.Fill = brush;
        }

        /// <summary>
        /// بوابة زر التنفيذ: كل الشروط معًا، وسبب الحجب مكتوب
        /// في نص الترحيل حتى لا يكون زرًا صامتًا معطَّلًا.
        /// </summary>
        private void UpdateExecuteGate()
        {
            string? block = null;
            if (_pgBusy)
                block = "عملية PostgreSQL جارية الآن.";
            else if (PgEnabledBox.IsChecked != true)
                block = "PostgreSQL غير مفعَّل صراحة.";
            else if (_pgStatus is null || !_pgStatus.IsReady)
                block = "فحص اتصال ناجح لم يحدث بعد لهذا الإعداد.";
            else if (LastAudit is null)
                block = "تدقيق النموذج لم يُحسب بعد.";
            else if (LastAudit.Blockers > 0)
                block = $"في تدقيق النموذج {LastAudit.Blockers} "
                        + "مانعًا؛ التنفيذ محجوب حتى تُرفع.";
            else if (!string.Equals(
                         PgConfirmBox.Text.Trim(),
                         PgDatabaseBox.Text.Trim(),
                         StringComparison.Ordinal)
                     || PgDatabaseBox.Text.Trim().Length == 0)
                block = "اكتب اسم قاعدة الهدف حرفيًا في حقل التأكيد.";
            ExecuteMigrationButton.IsEnabled = block is null;
            if (block is not null && !_pgBusy)
                PgMigrationText.Text = "التنفيذ محجوب: " + block;
        }
    }
}
