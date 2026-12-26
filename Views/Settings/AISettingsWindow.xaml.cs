using System;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using SimpleAccountingAppNew.Services;

namespace SimpleAccountingAppNew.Views.Settings
{
    public partial class AISettingsWindowContent : ReportsAdminContentBase
    {
        private const string Key = "TripleA_GeminiAPI_Key";
        private static readonly HttpClient _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
        
        public AISettingsWindowContent()
        {
            InitializeComponent();
            SetUnsavedChangesTitle("إعدادات المساعد الذكي");
            // إعدادات (مفتاح API): Admin/Manager فقط؛ لا يُحمَّل
            // المفتاح في الحقل أصلًا عند الرفض
            GuardWindowPermissionOnLoad(AppPermission.ManageSettings);
            EnableDirtyTracking();
            if (PermissionService.CanCurrentUser(AppPermission.ManageSettings))
                LoadApiKey();
            ResetTrackedDirty();
        }

        private void LoadApiKey()
        {
            try
            {
                var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(AppProfile.RegistryRoot);
                if (key != null)
                {
                    var encrypted = key.GetValue(Key) as byte[];
                    key.Close();
                    
                    if (encrypted != null)
                    {
                        var apiKey = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                        if (apiKey != null)
                        {
                            ApiKeyBox.Password = Encoding.UTF8.GetString(apiKey);
                        }
                    }
                }
            }
            catch
            {
                // المفتاح غير موجود، سيبقى فارغاً
            }
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (SaveApiKey())
                CloseHost(dialogResult: true);
        }

        // حفظ حارس المغادرة بمسار زر الحفظ نفسه بلا إغلاق الحوار.
        public override Task<bool> SaveUnsavedChangesAsync() =>
            Task.FromResult(SaveApiKey());

        // تجاهل حارس المغادرة: إعادة تحميل المفتاح المحفوظ.
        public override void DiscardUnsavedChanges()
        {
            ApiKeyBox.Password = string.Empty;
            if (PermissionService.CanCurrentUser(AppPermission.ManageSettings))
                LoadApiKey();
            ResetTrackedDirty();
        }

        public override void RefreshOnActivate()
        {
            if (!HasUnsavedChanges
                && PermissionService.CanCurrentUser(AppPermission.ManageSettings))
            {
                LoadApiKey();
                ResetTrackedDirty();
            }
        }

        private bool SaveApiKey()
        {
            if (!PermissionService.RequireOrWarn(AppPermission.ManageSettings, HostWindow))
                return false;
            string apiKey = ApiKeyBox.Password.Trim();
            
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                MessageBox.Show("الرجاء إدخال مفتاح API صحيح", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            try
            {
                var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(AppProfile.RegistryRoot, true);
                if (key == null)
                {
                    key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(AppProfile.RegistryRoot);
                }
                
                var encrypted = ProtectedData.Protect(
                    Encoding.UTF8.GetBytes(apiKey),
                    null,
                    DataProtectionScope.CurrentUser);
                
                key.SetValue(Key, encrypted);
                key.Close();
                
                MessageBox.Show("تم حفظ المفتاح بنجاح!", "تم", MessageBoxButton.OK, MessageBoxImage.Information);
                ResetTrackedDirty();
                return true;
            }
            catch (Exception ex)
            {
                Services.ArabicError.Show(HostWindow, "حفظ مفتاح المساعد الذكي", ex.InnerException ?? ex);
                return false;
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DiscardUnsavedChanges();
            CloseHost(dialogResult: false);
        }

        private async void TestButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button testButton)
                testButton.IsEnabled = false; // منع النقر المتكرر أثناء الاختبار
            try
            {
            string apiKey = ApiKeyBox.Password.Trim();
            
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                MessageBox.Show("الرجاء إدخال مفتاح API أولاً", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                _httpClient.DefaultRequestHeaders.Clear();
                _httpClient.DefaultRequestHeaders.Add("x-goog-api-key", apiKey);
                
                // اختبار endpoint models
                // المفتاح في الترويسة فقط — لا يوضع في الرابط حتى لا يتسرب لسجلات الخوادم/الوسطاء
                var modelsUrl = "https://generativelanguage.googleapis.com/v1beta/models";
                var response = await _httpClient.GetAsync(modelsUrl);
                var body = await response.Content.ReadAsStringAsync();
                
                if (response.IsSuccessStatusCode)
                {
                    // استخراج النماذج المتاحة من استجابة ListModels
                    var modelsToTest = new List<string>();
                    try
                    {
                        var modelsJson = JsonSerializer.Deserialize<JsonElement>(body);
                        if (modelsJson.TryGetProperty("models", out var modelsArray))
                        {
                            foreach (var model in modelsArray.EnumerateArray())
                            {
                                if (model.TryGetProperty("name", out var nameProp))
                                {
                                    var modelName = nameProp.GetString();
                                    if (modelName != null && modelName.Contains("flash"))
                                    {
                                        modelsToTest.Add(modelName.Replace("models/", ""));
                                    }
                                }
                            }
                        }
                    }
                    catch
                    {
                        // إذا فشل التحليل، استخدم النموذج الافتراضي
                        modelsToTest.Add("gemini-flash-latest");
                    }

                    if (modelsToTest.Count == 0)
                    {
                        modelsToTest.Add("gemini-flash-latest");
                    }

                    bool success = false;
                    string lastError = "";
                    
                    foreach (var model in modelsToTest.Take(3)) // جرب أول 3 نماذج فقط
                    {
                        try
                        {
                            var generateUrl = $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent";
                            var payload = @"{
                                ""contents"": [{
                                    ""parts"": [{""text"": ""test""}]
                                }]
                            }";
                            
                            var content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");
                            var genResponse = await _httpClient.PostAsync(generateUrl, content);
                            _ = await genResponse.Content.ReadAsStringAsync(); // يُقرأ ولا يُعرض خامًا
                            
                            if (genResponse.IsSuccessStatusCode)
                            {
                                success = true;
                                MessageBox.Show($"✅ المفتاح صحيح ويعمل بشكل جيد!\n\nالنموذج المستخدم: {model}\nيمكنك الآن استخدام المساعد الذكي.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                                break;
                            }
                            else
                            {
                                var statusCode = (int)genResponse.StatusCode;
                                // 429 و 503 تعني المفتاح صحيح لكن الخدمة مشغولة
                                if (statusCode == 429 || statusCode == 503 || statusCode >= 500)
                                {
                                    lastError = $"المفتاح صحيح لكن الخدمة مشغولة حالياً (خطأ {statusCode}). حاول مرة أخرى بعد دقائق.";
                                }
                                else
                                {
                                    // جسم رد الخدمة الخام لا يُعرض:
                                    // رسالة عربية برقم الخطأ فقط.
                                    lastError = $"رفضت الخدمة الطلب (خطأ {statusCode}). تأكد من صحة المفتاح وصلاحياته ثم أعد المحاولة.";
                                }
                            }
                        }
                        catch (TaskCanceledException)
                        {
                            lastError = $"انتهت مهلة الاتصال للنموذج {model}";
                            continue;
                        }
                    }
                    
                    if (!success)
                    {
                        MessageBox.Show($"المفتاح يعمل مع Models لكنه فشل مع جميع النماذج:\n{lastError}", "فشل جزئي", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
                else
                {
                    MessageBox.Show(
                        $"تعذّر الاتصال بخدمة المساعد الذكي (خطأ {(int)response.StatusCode}). " +
                        "تأكد من الاتصال بالإنترنت وصحة المفتاح ثم أعد المحاولة.",
                        "فشل", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (TaskCanceledException)
            {
                MessageBox.Show("انتهت مهلة الاتصال (Timeout). قد يكون الخادم مشغولاً أو بطيء. حاول مرة أخرى.", "انتهت المهلة", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                Services.ArabicError.Show(HostWindow, "اختبار اتصال المساعد الذكي", ex.InnerException ?? ex);
            }
            }
            finally
            {
                if (sender is System.Windows.Controls.Button clickedButton)
                    clickedButton.IsEnabled = true;
            }
        }
    }
}
