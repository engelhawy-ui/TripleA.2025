// ProfessionalContractsPage.Shell.cs — وجه استضافة العقود
// المهنية في الـShell (W3-wire): عقد دورة الحياة الرسمي
// IShellPageLifecycle. التحميل async قائم أصلًا عند Loaded
// مع إلغاء عند Unloaded؛ هنا تُطبَّق بارامترات الرابط
// العميق فعليًا: clientId يقيّد القائمة بعقود ذلك العميل
// (نطاق يُلغى بزر «مسح» القائم)، وcontractId+contractSource
// يحدّدان العقد عند التحميل. لا حارس تغييرات على الصفحة:
// التحرير في حوارات License/SupervisionContractForm
// بحارسها المسجل على نافذتها هي.
using System;
using SimpleAccountingAppNew.Services;
using SimpleAccountingAppNew.Services.Navigation;

namespace SimpleAccountingAppNew
{
    public partial class ProfessionalContractsPage : IShellPageLifecycle
    {
        private bool _shellDisposed;

        /// <summary>نطاق العميل الحالي من رابط عميق إن وُجد.</summary>
        public int? ClientScopeId => _clientScopeId;

        public void OnShellInitialize(NavigationParameters parameters)
        {
            ApplyShellParameters(parameters);
            // التحميل عند Loaded القائم يقرأ النطاق/التحديد
            // المضبوطين هنا؛ إن كانت الصفحة محمّلة أصلًا
            // (إعادة استخدام) يُعاد التحميل بهما فورًا
            if (IsLoaded)
                _ = LoadContractsAsync();
        }

        public void OnShellRefresh(NavigationParameters parameters)
        {
            ApplyShellParameters(parameters);
            if (IsLoaded)
                _ = LoadContractsAsync();
            // غير محمّلة بعد: Loaded القائم سيحمّل بالبارامترات
            // الجديدة عند إلحاقها بالمضيف
        }

        public void OnShellDispose()
        {
            if (_shellDisposed)
                return;
            _shellDisposed = true;
            // إلغاء فقط بلا Dispose: التحميل الجاري ممسك بالرمز
            _loadCts?.Cancel();
            _loadCts = null;
        }

        private void ApplyShellParameters(NavigationParameters parameters)
        {
            int? clientId = parameters.GetInt(ShellParameterKeys.ClientId);
            if (clientId.HasValue)
                _clientScopeId = clientId;

            int? contractId =
                parameters.GetInt(ShellParameterKeys.ContractId);
            if (contractId.HasValue)
            {
                _preselectedContractId = contractId;
                _preselectedContractSource =
                    parameters.GetString(ShellParameterKeys.ContractSource)
                        switch
                        {
                            "License" => GlobalSearchContractSource.License,
                            "Supervision" =>
                                GlobalSearchContractSource.Supervision,
                            "Legacy" => GlobalSearchContractSource.Legacy,
                            _ => _preselectedContractSource
                        };
            }
        }
    }
}
