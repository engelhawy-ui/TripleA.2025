// مخزن رموز OAuth المشفر بـ DPAPI (خدمة فرعية مستقلة كما كانت).
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Google.Apis.Util.Store;
using Newtonsoft.Json;

namespace SimpleAccountingAppNew.Services
{
    /// <summary>
    /// مخزن رموز OAuth يحفظ الرمز مشفراً بـ DPAPI (نطاق CurrentUser) —
    /// نفس أسلوب تشفير مفتاح Gemini في هذا المشروع. لا يُستخدم FileDataStore الافتراضي
    /// لأنه يحفظ الرموز كنص صريح على القرص.
    /// الملفات في %AppData%\TripleA\google-token\
    /// </summary>
    internal sealed class DpapiDataStore : IDataStore
    {
        private readonly string _folderPath;

        public DpapiDataStore(string folderPath)
        {
            _folderPath = folderPath;
            Directory.CreateDirectory(_folderPath);
        }

        private string GetFilePath<T>(string key)
        {
            string safeKey = GetSafeKey(key);
            string typeName = typeof(T).FullName ?? typeof(T).Name;
            return Path.Combine(_folderPath, $"{safeKey}__{typeName}.token");
        }

        private static string GetSafeKey(string key)
        {
            var invalidChars = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(key.Length);
            foreach (char c in key)
            {
                sb.Append(invalidChars.Contains(c) ? '_' : c);
            }
            return sb.ToString();
        }

        public Task StoreAsync<T>(string key, T value)
        {
            string json = JsonConvert.SerializeObject(value);
            byte[] plainBytes = Encoding.UTF8.GetBytes(json);
            byte[] encrypted = ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);
            SyncAtomicFile.WriteAllBytes(GetFilePath<T>(key), encrypted);
            return Task.CompletedTask;
        }

        public Task<T> GetAsync<T>(string key)
        {
            string path = GetFilePath<T>(key);
            if (!File.Exists(path))
            {
                return Task.FromResult(default(T)!);
            }

            try
            {
                byte[] encrypted = File.ReadAllBytes(path);
                byte[] plainBytes = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                string json = Encoding.UTF8.GetString(plainBytes);
                T value = JsonConvert.DeserializeObject<T>(json)!;
                return Task.FromResult(value);
            }
            catch
            {
                // ملف تالف أو نُقل من جهاز/حساب آخر (DPAPI مرتبط بالجهاز والحساب) —
                // نعامله كأنه غير موجود بدل أن ينهار البرنامج.
                return Task.FromResult(default(T)!);
            }
        }

        public Task DeleteAsync<T>(string key)
        {
            string path = GetFilePath<T>(key);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
            return Task.CompletedTask;
        }

        public Task ClearAsync()
        {
            if (Directory.Exists(_folderPath))
            {
                foreach (string file in Directory.GetFiles(_folderPath, "*.token"))
                {
                    try { File.Delete(file); } catch (Exception ex) { App.LogException(ex, "DeleteTokenFile"); }
                }
            }
            return Task.CompletedTask;
        }
    }
}
