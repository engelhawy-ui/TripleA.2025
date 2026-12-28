// عميل Drive والملفات المشاركة (منطق نقي: SelectRemoteFolder/SelectRemoteDatabase).
// تفكيك معماري فقط (partial/ملف مستقل) — الأسطر منقولة حرفيًا بلا تغيير سلوك أو واجهة.
using System.IO;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Download;
using Google.Apis.Drive.v3;
using Google.Apis.Services;
using Google.Apis.Upload;
using DriveFile = Google.Apis.Drive.v3.Data.File;

namespace SimpleAccountingAppNew.Services
{
    public sealed partial class GoogleDriveSyncService
    {
        // ---------------------------------------------------------------
        // OAuth + إنشاء خدمة درايف
        // ---------------------------------------------------------------

        /// <summary>
        /// رفع صفحة HTML كشف حساب إلى Drive المستخدم نفسه ومشاركتها
        /// «أي شخص لديه الرابط — للعرض فقط». الاسم عشوائي من
        /// المستدعي، ولا يُرسل شيء لأي عميل هنا.
        /// </summary>
        public async Task<(string FileId, string Url)> UploadSharedHtmlAsync(
            string fileName, string html, CancellationToken cancellationToken = default)
        {
            AppProfile.ThrowIfTrial("UploadSharedHtmlAsync");
            AppProfile.ThrowIfProduction("UploadSharedHtmlAsync");
            var service = await GetDriveServiceAsync(cancellationToken);
            var metadata = new DriveFile { Name = fileName, MimeType = "text/html" };
            using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(html));
            var create = service.Files.Create(metadata, stream, "text/html");
            create.Fields = "id,webViewLink";
            var file = await create.UploadAsync(cancellationToken);
            if (file.Status != Google.Apis.Upload.UploadStatus.Completed || create.ResponseBody?.Id == null)
                throw new InvalidOperationException("تعذّر رفع كشف الحساب إلى Google Drive.");
            string fileId = create.ResponseBody.Id;
            try
            {
                var permission = new Google.Apis.Drive.v3.Data.Permission
                    { Type = "anyone", Role = "reader" };
                await service.Permissions.Create(permission, fileId).ExecuteAsync(cancellationToken);
                var get = service.Files.Get(fileId);
                get.Fields = "id,webViewLink";
                var shared = await get.ExecuteAsync(cancellationToken);
                string url = shared.WebViewLink
                    ?? $"https://drive.google.com/file/d/{fileId}/view?usp=sharing";
                return (fileId, url);
            }
            catch (Exception ex)
            {
                // فشل بعد الرفع (مشاركة/قراءة رابط) لا يترك
                // ملف كشف يتيمًا — وربما مشاركًا فعلًا — بلا
                // سجل ينتهي به أو يُلغى منه: احذفه ثم ارمِ
                // الخطأ الأصلي، وفشل الحذف يُعلن بمعرّف الملف.
                try
                {
                    await service.Files.Delete(fileId)
                        .ExecuteAsync(cancellationToken);
                }
                catch (Exception deleteEx)
                {
                    throw new InvalidOperationException(
                        "رُفع كشف الحساب لكن تعذّرت مشاركته وتعذّر حذف الملف، "
                        + $"فحذفه يدويًا من Google Drive (معرّف الملف: {fileId}). "
                        + $"المشاركة: {ex.Message} | الحذف: {deleteEx.Message}", ex);
                }
                throw;
            }
        }

        /// <summary>حذف ملف كشف حساب مشارك من Drive نهائيًا (إلغاء الرابط).</summary>
        public async Task DeleteSharedFileAsync(
            string fileId, CancellationToken cancellationToken = default)
        {
            AppProfile.ThrowIfTrial("DeleteSharedFileAsync");
            AppProfile.ThrowIfProduction("DeleteSharedFileAsync");
            var service = await GetDriveServiceAsync(cancellationToken);
            try
            {
                await service.Files.Delete(fileId).ExecuteAsync(cancellationToken);
            }
            catch (Google.GoogleApiException ex)
                when (ex.HttpStatusCode == System.Net.HttpStatusCode.NotFound)
            {
                // محذوف يدويًا أصلًا: الغاية (لا ملف مشارك)
                // تحققت، فالحذف متسامح مع التكرار ولا يعلق
                // سجل الرابط في إعادة محاولة أبدية.
            }
        }

        private async Task<DriveService> GetDriveServiceAsync(CancellationToken cancellationToken)
        {
            if (_driveService != null)
            {
                return _driveService;
            }

            var clientSecrets = LoadClientSecrets();
            var credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
                clientSecrets.Secrets,
                new[] { DriveService.Scope.DriveFile },
                TokenUserKey,
                cancellationToken,
                _dataStore);

            _driveService = new DriveService(new BaseClientService.Initializer
            {
                HttpClientInitializer = credential,
                ApplicationName = "TRIPLE.A"
            });

            return _driveService;
        }

        /// <summary>
        /// تحميل بيانات اعتماد جوجل من ملف client_secret.json.
        /// ترتيب البحث: %AppData%\TripleA\client_secret.json ثم بجانب ملف البرنامج التنفيذي.
        /// </summary>
        private static GoogleClientSecrets LoadClientSecrets()
        {
            string appDataPath = Path.Combine(TripleAFolder, "client_secret.json");
            string exePath = Path.Combine(AppContext.BaseDirectory, "client_secret.json");

            string? foundPath = File.Exists(appDataPath) ? appDataPath
                : File.Exists(exePath) ? exePath
                : null;

            if (foundPath == null)
            {
                throw new ClientSecretMissingException(
                    "لم يتم العثور على ملف بيانات اعتماد جوجل (client_secret.json).\n\n" +
                    "يرجى إعادة تسمية الملف الذي نزّلته من Google Cloud Console إلى client_secret.json " +
                    "وضعه في أحد المكانين التاليين:\n" +
                    $"• {appDataPath}\n" +
                    $"• {exePath}\n\n" +
                    "بدون هذا الملف لا يمكن للبرنامج الاتصال بجوجل درايف.");
            }

            using var stream = new FileStream(foundPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return GoogleClientSecrets.FromStream(stream);
        }

        // ---------------------------------------------------------------
        // المجلد والملف على درايف
        // ---------------------------------------------------------------

        // ---------------------------------------------------------------
        // ملفات/مجلدات مكررة على درايف: Drive يسمح بنفس الاسم مرات،
        // وأخذ «أول نتيجة» بـPageSize=1 كان اختيارًا صامتًا غير
        // حتمي (ترتيب API غير مضمون) قد يزامن نسخة ويترك أخرى
        // تتقادم ثم تُستعاد يومًا كأنها الحالية. القاعدة الموثقة:
        // تُجلب كل المطابقات (بصفحاتها)، ويُختار واحد حتميًا:
        //   مجلد TripleA: الذي يحتوي database.db أولًا (حتى لا
        //     يُنشأ ملف ثانٍ في مجلد فارغ مكرر)، ثم المحفوظ
        //     معرفه، ثم الأقدم إنشاءً، ثم أصغر Id أبجديًا.
        //   ملف database.db: المحفوظ معرفه أولًا (استقرار وحارس
        //     الرفع يقارن محتواه فعليًا)، ثم الأحدث تعديلًا، ثم
        //     أصغر Id أبجديًا.
        // المختار يُحفظ معرفه في الحالة فتستقر المزامنات التالية
        // عليه، ويُحفظ تحذير عربي ظاهر في الشارة حتى يؤكد بحث
        // لاحق زوال التكرار. لا حذف تلقائي لأي مكرر أبدًا — حذف
        // نسخة قاعدة قرار المستخدم بعد مراجعتها على درايف.
        // ---------------------------------------------------------------

        /// <summary>اختيار حتمي لمجلد المزامنة من مكررات (نقي، قابل للاختبار).</summary>
        internal static DriveFile? SelectRemoteFolder(
            IReadOnlyList<DriveFile> candidates, string? preferredId,
            IReadOnlySet<string> folderIdsContainingDatabase) =>
            candidates
                .OrderByDescending(f => folderIdsContainingDatabase.Contains(f.Id))
                .ThenByDescending(f => string.Equals(f.Id, preferredId, StringComparison.Ordinal))
                .ThenBy(f => f.CreatedTime ?? DateTime.MaxValue)
                .ThenBy(f => f.Id, StringComparer.Ordinal)
                .FirstOrDefault();

        /// <summary>اختيار حتمي لملف القاعدة من مكررات (نقي، قابل للاختبار).</summary>
        internal static DriveFile? SelectRemoteDatabase(
            IReadOnlyList<DriveFile> candidates, string? preferredId) =>
            candidates
                .OrderByDescending(f => string.Equals(f.Id, preferredId, StringComparison.Ordinal))
                .ThenByDescending(f => f.ModifiedTime ?? DateTime.MinValue)
                .ThenBy(f => f.Id, StringComparer.Ordinal)
                .FirstOrDefault();

        /// <summary>كل نتائج بحث درايف بصفحاتها (سقف 20 صفحة × 100) لا أول نتيجة فقط.</summary>
        private static async Task<List<DriveFile>> ListAllDriveFilesAsync(
            DriveService service, string query, string fields,
            CancellationToken cancellationToken)
        {
            var all = new List<DriveFile>();
            string? pageToken = null;
            for (int page = 0; page < 20; page++)
            {
                var listRequest = service.Files.List();
                listRequest.Q = query;
                listRequest.Fields = "nextPageToken,files(" + fields + ")";
                listRequest.Spaces = "drive";
                listRequest.PageSize = 100;
                listRequest.PageToken = pageToken;
                var listResult = await listRequest.ExecuteAsync(cancellationToken);
                if (listResult.Files != null)
                    all.AddRange(listResult.Files);
                pageToken = listResult.NextPageToken;
                if (string.IsNullOrEmpty(pageToken))
                    break;
            }
            return all;
        }

        private async Task<string> EnsureRemoteFolderAsync(DriveService service, CloudSyncState state, CancellationToken cancellationToken)
        {
            string? previousFolderId = state.RemoteFolderId;
            string? previousWarning = state.DuplicateFolderWarning;

            // كل مجلدات TripleA المطابقة (بصلاحية DriveFile لا تظهر
            // إلا التي أنشأها التطبيق) لا أول واحد فقط
            var candidates = await ListAllDriveFilesAsync(service,
                $"name = '{RemoteFolderName}' and mimeType = 'application/vnd.google-apps.folder' and trashed = false",
                "id,name,mimeType,createdTime,modifiedTime,trashed",
                cancellationToken);

            // المعرف المحفوظ إن كان ما زال مجلد TripleA فعلًا ولم
            // يظهر في البحث (ترقيم/تأخر فهرسة) يُضم للمرشحين؛
            // مجلد أُعيدت تسميته أو لم يعد مجلدًا لا يُستخدم صامتًا
            if (!string.IsNullOrEmpty(state.RemoteFolderId)
                && candidates.All(f => f.Id != state.RemoteFolderId))
            {
                try
                {
                    var getRequest = service.Files.Get(state.RemoteFolderId);
                    getRequest.Fields = "id,name,mimeType,createdTime,modifiedTime,trashed";
                    var existing = await getRequest.ExecuteAsync(cancellationToken);
                    if (existing != null && existing.Trashed != true
                        && string.Equals(existing.Name, RemoteFolderName, StringComparison.Ordinal)
                        && string.Equals(existing.MimeType,
                            "application/vnd.google-apps.folder", StringComparison.Ordinal))
                    {
                        candidates.Add(existing);
                    }
                    else if (existing != null)
                    {
                        LogError($"EnsureRemoteFolder: saved folder id {state.RemoteFolderId} " +
                                 $"is no longer a '{RemoteFolderName}' folder; ignoring it");
                    }
                }
                catch (Exception ex) when (ex.Message.Contains("404") || ex.Message.Contains("Not Found"))
                {
                    // المجلد حُذف من درايف — البحث/الإنشاء أدناه هو الحكم
                }
            }

            if (candidates.Count > 0)
            {
                var containing = new HashSet<string>(StringComparer.Ordinal);
                if (candidates.Count > 1)
                {
                    foreach (DriveFile folder in candidates)
                    {
                        var inside = await ListAllDriveFilesAsync(service,
                            $"name = '{RemoteDatabaseName}' and '{folder.Id}' in parents and trashed = false",
                            "id", cancellationToken);
                        if (inside.Count > 0)
                            containing.Add(folder.Id);
                    }
                }

                DriveFile chosen = SelectRemoteFolder(
                    candidates, state.RemoteFolderId, containing)!;
                state.RemoteFolderId = chosen.Id;
                state.DuplicateFolderWarning = candidates.Count > 1
                    ? $"يوجد {candidates.Count} مجلدات باسم «{RemoteFolderName}» على جوجل درايف. " +
                      "البرنامج يستخدم واحدًا محددًا حتميًا (الذي يحتوي قاعدة البيانات، " +
                      "ثم المحفوظ معرفه، ثم الأقدم) ويحفظ معرفه، ولن يحذف الباقي تلقائيًا. " +
                      "راجع المجلدات على درايف واحذف المكرر الفارغ/القديم بنفسك بعد التأكد."
                    : null;
                if (candidates.Count > 1)
                {
                    state.DuplicateWarningUtc = DateTime.UtcNow;
                    LogError($"EnsureRemoteFolder: {candidates.Count} duplicate " +
                             $"'{RemoteFolderName}' folders; chose {chosen.Id} deterministically");
                }
                if (previousFolderId != state.RemoteFolderId
                    || previousWarning != state.DuplicateFolderWarning)
                {
                    SaveState(state);
                }
                return chosen.Id;
            }

            // لا مجلد: الإنشاء، ومسح أي تحذير تكرار قديم زال سببه
            var folderMetadata = new DriveFile
            {
                Name = RemoteFolderName,
                MimeType = "application/vnd.google-apps.folder"
            };
            var createRequest = service.Files.Create(folderMetadata);
            createRequest.Fields = "id";
            var created = await createRequest.ExecuteAsync(cancellationToken);
            state.RemoteFolderId = created.Id;
            state.DuplicateFolderWarning = null;
            SaveState(state);
            return created.Id;
        }

        private async Task<DriveFile?> FindRemoteDatabaseAsync(DriveService service, CloudSyncState state, string folderId, CancellationToken cancellationToken)
        {
            string? previousFileId = state.RemoteFileId;
            string? previousWarning = state.DuplicateFileWarning;

            // كل ملفات database.db داخل مجلد المزامنة لا أول واحد فقط
            var candidates = await ListAllDriveFilesAsync(service,
                $"name = '{RemoteDatabaseName}' and '{folderId}' in parents and trashed = false",
                "id,name,md5Checksum,modifiedTime,createdTime,headRevisionId,parents,trashed",
                cancellationToken);

            // المعرف المحفوظ إن كان ما زال database.db داخل هذا
            // المجلد ولم يظهر في البحث يُضم للمرشحين؛ ملف أُعيدت
            // تسميته أو نُقل خارج المجلد لا يُكتب فوقه صامتًا
            if (!string.IsNullOrEmpty(state.RemoteFileId)
                && candidates.All(f => f.Id != state.RemoteFileId))
            {
                try
                {
                    var getRequest = service.Files.Get(state.RemoteFileId);
                    getRequest.Fields = "id,name,md5Checksum,modifiedTime,createdTime,headRevisionId,parents,trashed";
                    var existing = await getRequest.ExecuteAsync(cancellationToken);
                    if (existing != null && existing.Trashed != true
                        && string.Equals(existing.Name, RemoteDatabaseName, StringComparison.Ordinal)
                        && existing.Parents != null && existing.Parents.Contains(folderId))
                    {
                        candidates.Add(existing);
                    }
                    else if (existing != null)
                    {
                        LogError($"FindRemoteDatabase: saved file id {state.RemoteFileId} " +
                                 "is no longer database.db inside the sync folder; ignoring it");
                        state.RemoteFileId = null;
                    }
                }
                catch (Exception ex) when (ex.Message.Contains("404") || ex.Message.Contains("Not Found"))
                {
                    // الملف حُذف من درايف — البحث بالاسم أعلاه هو الحكم
                    state.RemoteFileId = null;
                }
            }

            DriveFile? chosen = SelectRemoteDatabase(candidates, state.RemoteFileId);
            state.DuplicateFileWarning = candidates.Count > 1
                ? $"يوجد {candidates.Count} ملفات باسم «{RemoteDatabaseName}» داخل مجلد " +
                  $"«{RemoteFolderName}» على جوجل درايف. البرنامج يزامن واحدًا محددًا حتميًا " +
                  "(المحفوظ معرفه، ثم الأحدث تعديلًا) ويحفظ معرفه، ولن يحذف الباقي تلقائيًا " +
                  "ولا يكتب فوقه. راجع الملفات على درايف واحذف المكرر القديم بنفسك بعد التأكد " +
                  "أنه ليس النسخة التي تحتاجها."
                : null;
            if (candidates.Count > 1)
            {
                state.DuplicateWarningUtc = DateTime.UtcNow;
                LogError($"FindRemoteDatabase: {candidates.Count} duplicate " +
                         $"'{RemoteDatabaseName}' files in folder {folderId}; " +
                         $"chose {chosen?.Id} deterministically");
            }
            if (chosen != null)
                state.RemoteFileId = chosen.Id;
            if (previousFileId != state.RemoteFileId
                || previousWarning != state.DuplicateFileWarning)
            {
                SaveState(state);
            }
            return chosen;
        }

        private static async Task DownloadFileAsync(DriveService service, string fileId, string destinationPath, CancellationToken cancellationToken)
        {
            // تنزيل لمؤقت بجانب الوجهة ثم نقل ذري: تنزيل مقطوع لا
            // يترك ملفًا ناقصًا باسم الوجهة (نسخة تعارض/مؤقت مرحّل)
            string fullDest = Path.GetFullPath(destinationPath);
            string? destDir = Path.GetDirectoryName(fullDest);
            if (!string.IsNullOrEmpty(destDir))
                Directory.CreateDirectory(destDir);
            string tempPath = fullDest + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                var request = service.Files.Get(fileId);
                await using (var stream = new FileStream(tempPath, FileMode.CreateNew,
                                 FileAccess.Write, FileShare.None))
                {
                    var downloadProgress = await request.DownloadAsync(stream, cancellationToken);
                    if (downloadProgress.Status != DownloadStatus.Completed)
                    {
                        throw new InvalidOperationException($"فشل التنزيل: {downloadProgress.Exception?.Message ?? downloadProgress.Status.ToString()}");
                    }
                    stream.Flush(flushToDisk: true);
                }
                File.Move(tempPath, fullDest, overwrite: true);
            }
            finally
            {
                TryDeleteFile(tempPath);
            }
        }
    }
}
