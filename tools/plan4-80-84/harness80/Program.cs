// خطة 4 — مهمة 80: بروفة وهمية كاملة بالكود الحقيقي
// (UpdateSignature/DeltaUpdate/DatabaseAtRestEncryption/
// DeviceUpdateKey) ومفاتيح وهمية مؤقتة فقط. لا مفتاح إنتاج
// يُولَّد ولا يُكتب، لا قاعدة حية تُلمس، كل شيء في مجلد
// مؤقت يُحذف في النهاية. الحامي الوهمي AES-GCM بديل DPAPI
// (ويندوز فقط) عبر نفس الواجهة IDeviceKeyProtector.
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using SimpleAccountingAppNew.Services;

int passed = 0, failed = 0;
void Check(string name, bool condition, string detail = "")
{
    if (condition) { passed++; Console.WriteLine($"PASS {name}"); }
    else
    {
        failed++;
        Console.WriteLine($"FAIL {name} {detail}");
    }
}

string dir = Path.Combine(Path.GetTempPath(),
    "triplea-plan4-80-rehearsal-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
var now = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

try
{
    // ---------- توقيع التحديثات ----------
    Check("prod-roots-empty-not-armed",
        UpdateSignature.ProductionRootKeys.Length == 0
        && UpdateSignature.ProductionState
            == UpdateSignature.SigningState.NotArmed);

    TestKey NewKey(string role = "root")
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new KeyGenerationParameters(new SecureRandom(), 256));
        AsymmetricCipherKeyPair pair = gen.GenerateKeyPair();
        var priv = (Ed25519PrivateKeyParameters)pair.Private;
        var pub = (Ed25519PublicKeyParameters)pair.Public;
        return new TestKey(new UpdateSignature.TrustedKey(
            UpdateSignature.KeyIdForPublicKey(pub.GetEncoded()),
            Convert.ToBase64String(pub.GetEncoded()), role),
            priv.GetEncoded());
    }

    string Sha(byte[] b) =>
        Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
    string ShaText(string t) => Sha(Encoding.UTF8.GetBytes(t));

    string Envelope(IEnumerable<TestKey> keys, byte[] prefix, byte[] bytes) =>
        JsonSerializer.Serialize(new
        {
            signatures = keys.Select(key =>
            {
                var signer = new Ed25519Signer();
                signer.Init(true,
                    new Ed25519PrivateKeyParameters(key.PrivateKey, 0));
                byte[] payload =
                    UpdateSignature.SigningPayload(prefix, bytes);
                signer.BlockUpdate(payload, 0, payload.Length);
                return new
                {
                    keyId = key.Trusted.KeyId,
                    algorithm = "Ed25519",
                    signature = Convert.ToBase64String(
                        signer.GenerateSignature())
                };
            }).ToArray()
        });

    var roots = new[] { NewKey(), NewKey(), NewKey() };
    var release = NewKey("release");
    var release2 = NewKey("release");

    byte[] DeltaZip(params (string Path, string Content)[] files)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(
                   stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, content) in files)
            {
                var entry = archive.CreateEntry(path);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(content);
            }
        return stream.ToArray();
    }

    var newFiles = new[] { ("app.txt", "new-app"), ("sub/lib.txt", "new-lib") };
    byte[] deltaZip = DeltaZip(newFiles);

    byte[] Keyring(int version, TestKey authorized,
        string[] revoked, DateTime? expires = null) =>
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            product = "TRIPLE.A",
            keyringVersion = version,
            issuedUtc = now.AddDays(-1).ToString("o"),
            expiresUtc = (expires ?? now.AddDays(90)).ToString("o"),
            releaseKeys = new[]
            {
                new
                {
                    keyId = authorized.Trusted.KeyId,
                    publicKeyBase64 = authorized.Trusted.PublicKeyBase64,
                    role = "release",
                    notBeforeUtc = now.AddDays(-1).ToString("o"),
                    notAfterUtc = now.AddDays(90).ToString("o")
                }
            },
            revokedKeyIds = revoked
        }) + "\n");

    byte[] Descriptor(string version, int keyringVersion) =>
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            schemaVersion = 2,
            product = "TRIPLE.A",
            version,
            channel = "stable",
            issuedUtc = now.AddDays(-1).ToString("o"),
            expiresUtc = now.AddDays(90).ToString("o"),
            minVersion = "v9.9.8",
            keyringVersion,
            // البيان يجب أن يغطي المثبّت وبيان الجزئي وحزمته.
            assets = new[]
            {
                new
                {
                    name = $"triplea.{version}.delta.zip",
                    sha256 = Sha(deltaZip),
                    size = (long)deltaZip.Length
                },
                new
                {
                    name = "manifest.json",
                    sha256 = ShaText("dummy-manifest"),
                    size = (long)Encoding.UTF8.GetByteCount("dummy-manifest")
                },
                new
                {
                    name = $"triplea.{version}.setup.exe",
                    sha256 = ShaText("dummy-installer"),
                    size = (long)Encoding.UTF8.GetByteCount("dummy-installer")
                }
            }
        }) + "\n");

    UpdateSignature.DescriptorVerdict Verify(
        byte[] descriptor, TestKey descriptorSigner,
        byte[] keyring, IEnumerable<TestKey> keyringSigners,
        string expectedTag = "v9.9.9", string current = "v9.9.8",
        Version? rollbackFloor = null, int? keyringFloor = null) =>
        UpdateSignature.Verify(descriptor,
            Envelope(new[] { descriptorSigner },
                UpdateSignature.DescriptorSigningPrefix, descriptor),
            keyring,
            Envelope(keyringSigners,
                UpdateSignature.KeyringSigningPrefix, keyring),
            expectedTag, current, rollbackFloor, keyringFloor, now,
            roots.Select(r => r.Trusted).ToArray(), 2,
            Array.Empty<string>());

    byte[] keyring1 = Keyring(1, release, Array.Empty<string>());
    byte[] descriptor = Descriptor("v9.9.9", 1);

    var ok = Verify(descriptor, release, keyring1, roots.Take(2));
    Check("signed-chain-2of3-verifies", ok.IsVerified, ok.Error);
    Check("descriptor-asset-hash-bound",
        ok.TryGetAsset("triplea.v9.9.9.delta.zip", out string assetSha,
            out long assetSize)
        && assetSha == Sha(deltaZip) && assetSize == deltaZip.Length);

    var oneRoot = Verify(descriptor, release, keyring1, roots.Take(1));
    Check("threshold-1of3-refused", oneRoot.IsRefused, oneRoot.Error);

    byte[] tamperedDescriptor = descriptor.ToArray();
    tamperedDescriptor[^3] ^= 0x01;
    // التوقيع على الأصل، والمحتوى معبث: يجب أن يُرفض.
    var tampered = UpdateSignature.Verify(tamperedDescriptor,
        Envelope(new[] { release },
            UpdateSignature.DescriptorSigningPrefix, descriptor),
        keyring1,
        Envelope(roots.Take(2),
            UpdateSignature.KeyringSigningPrefix, keyring1),
        "v9.9.9", "v9.9.8", null, null, now,
        roots.Select(r => r.Trusted).ToArray(), 2, Array.Empty<string>());
    Check("tampered-descriptor-refused", tampered.IsRefused, tampered.Error);

    // إلغاء: سجل 2 يأذن بمفتاح جديد ويلغي القديم؛ بيان القديم يُرفض.
    byte[] keyring2 = Keyring(2, release2,
        new[] { release.Trusted.KeyId });
    byte[] descriptor2 = Descriptor("v9.9.9", 2);
    var revoked = Verify(descriptor2, release, keyring2, roots.Take(2));
    Check("revoked-release-key-refused", revoked.IsRefused, revoked.Error);
    var rotated = Verify(descriptor2, release2, keyring2, roots.Skip(1));
    Check("rotated-release-key-verifies", rotated.IsVerified, rotated.Error);

    // أرضية السجل: سجل 1 القديم مرفوض بعد قبول 2 (لا إحياء ملغي).
    var oldKeyring = Verify(descriptor, release, keyring1, roots.Take(2),
        keyringFloor: 2);
    Check("old-keyring-below-floor-refused",
        oldKeyring.IsRefused, oldKeyring.Error);

    // أرضية الرجوع: دون الأرضية مرفوض (المساوي لها إعادة
    // تثبيت مسموحة بتصميم الحد)، وليست أحدث من الحالية مرفوضة.
    var rollback = Verify(descriptor, release, keyring1, roots.Take(2),
        rollbackFloor: new Version(9, 9, 10));
    var notNewer = Verify(descriptor, release, keyring1, roots.Take(2),
        current: "v9.9.9");
    Check("version-below-rollback-floor-refused",
        rollback.IsRefused && notNewer.IsRefused,
        rollback.Error + " | " + notNewer.Error);

    // سجل منتهٍ مرفوض.
    byte[] expiredKeyring = Keyring(1, release, Array.Empty<string>(),
        expires: now.AddDays(-1));
    var expired = Verify(descriptor, release, expiredKeyring, roots.Take(2));
    Check("expired-keyring-refused", expired.IsRefused, expired.Error);

    // أرضيتا الرجوع/السجل لا تنخفضان على القرص.
    var floorPath = Path.Combine(dir, "rollback-floor.txt");
    var floor = new UpdateRollbackFloor(floorPath);
    floor.Record(new Version(9, 9, 9));
    floor.Record(new Version(9, 9, 8));
    Check("rollback-floor-never-lowers",
        floor.Read() == new Version(9, 9, 9));
    var kFloorPath = Path.Combine(dir, "keyring-floor.txt");
    var kFloor = new UpdateKeyringFloor(kFloorPath);
    kFloor.Record(2);
    kFloor.Record(1);
    Check("keyring-floor-never-lowers", kFloor.Read() == 2);

    // أصول منشورة وهمية تطابق البيان الموقّع، واختيار الجزئي.
    var published = new GitHubRelease
    {
        TagName = "v9.9.9",
        Assets = new[]
        {
            new GitHubAsset
            {
                Name = "manifest.json",
                Size = Encoding.UTF8.GetByteCount("dummy-manifest")
            },
            new GitHubAsset { Name = "manifest.json.sha256", Size = 65 },
            new GitHubAsset
            {
                Name = "triplea.v9.9.9.setup.exe",
                Size = Encoding.UTF8.GetByteCount("dummy-installer")
            },
            new GitHubAsset
            {
                Name = "triplea.v9.9.9.delta.zip", Size = deltaZip.Length
            },
            new GitHubAsset
            {
                Name = "triplea.v9.9.9.delta.zip.sha256", Size = 65
            }
        }
    };
    bool foundAssets = DeltaUpdate.TryFindDeltaAssets(published,
        out _, out _, out GitHubAsset? foundDelta, out _,
        out string findReason);
    Check("published-assets-match-signed-descriptor",
        ok.Descriptor != null
        && UpdateSignature.ValidateAgainstReleaseAssets(
            ok.Descriptor, published) == null
        && foundAssets
        && foundDelta?.Name == "triplea.v9.9.9.delta.zip",
        findReason);

    // ---------- تطبيق جزئي ورجوع ----------
    List<DeltaUpdate.ManifestFile> Manifest(
        params (string Path, string Content)[] files) =>
        files.Select(f => new DeltaUpdate.ManifestFile
        {
            Path = f.Path,
            Sha256 = ShaText(f.Content),
            Size = Encoding.UTF8.GetByteCount(f.Content)
        }).ToList();

    string install = Path.Combine(dir, "install");
    string extracted = Path.Combine(dir, "extracted");
    string backup = Path.Combine(dir, "backup");
    Directory.CreateDirectory(Path.Combine(install, "sub"));
    File.WriteAllText(Path.Combine(install, "app.txt"), "old-app");
    File.WriteAllText(Path.Combine(install, "sub", "lib.txt"), "old-lib");
    string zipPath = Path.Combine(dir, "delta.zip");
    File.WriteAllBytes(zipPath, deltaZip);
    var needed = Manifest(newFiles);
    Check("delta-extract-verified",
        DeltaUpdate.TryExtractNeededFiles(zipPath, extracted, needed,
            out string extractError), extractError);
    Check("delta-apply-success",
        DeltaUpdate.ApplyDeltaFiles(extracted, install, backup, needed,
            out string applyError)
        && File.ReadAllText(Path.Combine(install, "app.txt")) == "new-app"
        && File.ReadAllText(Path.Combine(install, "sub", "lib.txt"))
            == "new-lib"
        && File.ReadAllText(Path.Combine(backup, "app.txt")) == "old-app",
        applyError);

    // عبث الحزمة: بصمتها لا تطابق البيان الموقّع.
    byte[] tamperedZip = deltaZip.ToArray();
    tamperedZip[^1] ^= 0xFF;
    Check("tampered-delta-hash-mismatch", Sha(tamperedZip) != assetSha);

    // zip-slip مرفوض ولا يكتب خارج المرحلي.
    string slipZipPath = Path.Combine(dir, "slip.zip");
    File.WriteAllBytes(slipZipPath, DeltaZip(("../evil.txt", "evil")));
    string slipOut = Path.Combine(dir, "slip-out");
    Check("zip-slip-refused",
        !DeltaUpdate.TryExtractNeededFiles(slipZipPath, slipOut,
            Manifest(("../evil.txt", "evil")), out string slipError)
        && !File.Exists(Path.Combine(dir, "evil.txt")), slipError);

    // رجوع منتصف التطبيق الحقيقي: الأول يُستبدل ثم الثاني
    // يفشل (وجهته مجلد قائم) فيرجع الأول لأصله.
    string install2 = Path.Combine(dir, "install2");
    string extracted2 = Path.Combine(dir, "extracted2");
    string backup2 = Path.Combine(dir, "backup2");
    Directory.CreateDirectory(install2);
    Directory.CreateDirectory(extracted2);
    Directory.CreateDirectory(Path.Combine(install2, "b.txt"));
    File.WriteAllText(Path.Combine(install2, "a.txt"), "old-a");
    File.WriteAllText(Path.Combine(extracted2, "a.txt"), "new-a");
    File.WriteAllText(Path.Combine(extracted2, "b.txt"), "new-b");
    bool midOk = DeltaUpdate.ApplyDeltaFiles(extracted2, install2, backup2,
        Manifest(("a.txt", "new-a"), ("b.txt", "new-b")),
        out string midError);
    Check("mid-apply-failure-rolls-back",
        !midOk
        && File.ReadAllText(Path.Combine(install2, "a.txt")) == "old-a",
        midError);

    // بصمة خاطئة في البيان: رفض قبل أي مساس بالتثبيت.
    var badNeeded = new List<DeltaUpdate.ManifestFile>
    {
        new() { Path = "a.txt", Sha256 = ShaText("other"), Size = 5 }
    };
    Check("bad-manifest-hash-no-touch",
        !DeltaUpdate.ApplyDeltaFiles(extracted2, install2,
            Path.Combine(dir, "backup3"), badNeeded, out _)
        && File.ReadAllText(Path.Combine(install2, "a.txt")) == "old-a");

    // ---------- أسرار جهاز وختم قاعدة وهمية ----------
    var protector = new DummyAesProtector();
    string secretPath = Path.Combine(dir, "device-secret.json");
    var store = new DeviceSecretStore(secretPath, protector);
    byte[] key = store.GetOrCreateKey();
    var state = store.State();
    Check("device-secret-stable-fingerprint-only",
        key.Length == 32
        && store.GetOrCreateKey().SequenceEqual(key)
        && state != null
        && state.KeyFingerprintSha256
            == DeviceSecretStore.Fingerprint(key)
        && !File.ReadAllText(secretPath)
            .Contains(Convert.ToBase64String(key)));

    string plainDb = Path.Combine(dir, "dummy.db");
    string sealedDb = Path.Combine(dir, "dummy.db.enc");
    string restoredDb = Path.Combine(dir, "restored.db");
    byte[] dbBytes = Encoding.UTF8.GetBytes(
        "SQLite format 3\0dummy-no-real-data-" + new string('x', 4096));
    File.WriteAllBytes(plainDb, dbBytes);
    DatabaseAtRestEncryption.SealFile(plainDb, sealedDb, key);
    DatabaseAtRestEncryption.UnsealFile(sealedDb, restoredDb, key);
    Check("db-seal-roundtrip-byte-identical",
        DatabaseAtRestEncryption.IsSealedFile(sealedDb)
        && File.ReadAllBytes(restoredDb).SequenceEqual(dbBytes)
        && File.ReadAllBytes(plainDb).SequenceEqual(dbBytes));

    string nope = Path.Combine(dir, "nope.db");
    bool wrongKeyRefused = false, tamperRefused = false;
    try
    {
        DatabaseAtRestEncryption.UnsealFile(sealedDb, nope,
            RandomNumberGenerator.GetBytes(32));
    }
    catch (DatabaseEncryptionException) { wrongKeyRefused = true; }
    byte[] tamperedSeal = File.ReadAllBytes(sealedDb);
    tamperedSeal[^1] ^= 0xFF;
    string tamperedSealPath = Path.Combine(dir, "tampered.enc");
    File.WriteAllBytes(tamperedSealPath, tamperedSeal);
    try
    {
        DatabaseAtRestEncryption.UnsealFile(tamperedSealPath, nope, key);
    }
    catch (DatabaseEncryptionException) { tamperRefused = true; }
    Check("db-seal-wrong-key-and-tamper-refused-no-plain",
        wrongKeyRefused && tamperRefused && !File.Exists(nope));

    // ختم وإزالة صريح: فشل محقون يرجع كاملًا، ثم نجاح.
    string liveDb = Path.Combine(dir, "live-dummy.db");
    string liveSealed = Path.Combine(dir, "live-dummy.db.enc");
    string safety = Path.Combine(dir, "safety.db");
    File.WriteAllText(liveDb, "plain-dummy-db");
    bool injectedRefused = false;
    try
    {
        DatabaseAtRestEncryption.SealAndRemovePlain(
            liveDb, liveSealed, safety, key,
            () => throw new InvalidOperationException("dummy fault"));
    }
    catch (DatabaseEncryptionException) { injectedRefused = true; }
    Check("seal-remove-failure-full-rollback",
        injectedRefused
        && File.ReadAllText(liveDb) == "plain-dummy-db"
        && !File.Exists(liveSealed)
        && File.ReadAllText(safety) == "plain-dummy-db");
    DatabaseAtRestEncryption.SealAndRemovePlain(
        liveDb, liveSealed, safety, key);
    string liveRestored = Path.Combine(dir, "live-restored.db");
    DatabaseAtRestEncryption.UnsealFile(liveSealed, liveRestored, key);
    Check("seal-remove-success-unseals",
        !File.Exists(liveDb)
        && File.ReadAllText(liveRestored) == "plain-dummy-db");

    // سر تالف: رفض صريح، لا توليد صامت ييتم المختوم.
    File.WriteAllText(secretPath, "{corrupt");
    bool corruptRefused = false;
    try { store.GetOrCreateKey(); }
    catch (DatabaseEncryptionException) { corruptRefused = true; }
    Check("corrupt-device-secret-refused-no-regen", corruptRefused);

    // ---------- مفتاح جهاز التحديث الخاص ----------
    var deviceStore = new DeviceUpdateKeyStore(
        Path.Combine(dir, "update-device-key.json"), protector);
    var enrollment = deviceStore.Enrollment("v9.9.9");
    Check("device-key-pending-blocks-header",
        deviceStore.State().EnrollmentPending
        && !deviceStore.TryBuildHeaderValue(
            "https://updates.example.invalid/x", "updates.example.invalid",
            out _, out _));
    deviceStore.MarkEnrolled();
    bool headerOk = deviceStore.TryBuildHeaderValue(
        "https://updates.example.invalid/x", "updates.example.invalid",
        out string header, out string headerError);
    Check("device-key-header-private-host-only",
        headerOk
        && DeviceUpdateKeyStore.TryParseHeaderValue(
            header, out string deviceId, out byte[] rawKey)
        && deviceId == enrollment.DeviceId && rawKey.Length == 32
        && DeviceUpdateKeyStore.FingerprintOf(rawKey)
            == enrollment.KeyFingerprintSha256
        && !deviceStore.TryBuildHeaderValue(
            "https://github.com/x", "github.com", out _, out _),
        headerError);
    deviceStore.MarkRevoked();
    Check("device-key-revoked-blocks-header",
        !deviceStore.TryBuildHeaderValue(
            "https://updates.example.invalid/x", "updates.example.invalid",
            out _, out _));
    var rotatedEnrollment = deviceStore.Rotate("v9.9.9");
    Check("device-key-rotate-pending-new-fingerprint",
        rotatedEnrollment.KeyFingerprintSha256
            != enrollment.KeyFingerprintSha256
        && deviceStore.State().EnrollmentPending
        && !deviceStore.State().IsRevoked);
}
finally
{
    try { Directory.Delete(dir, recursive: true); } catch { }
}

Console.WriteLine($"RESULT passed={passed} failed={failed}");
return failed == 0 ? 0 : 1;

sealed record TestKey(
    UpdateSignature.TrustedKey Trusted, byte[] PrivateKey);

// حامي وهمي للهارنس فقط: AES-256-GCM بمفتاح مؤقت في الذاكرة،
// بديل DPAPI (ويندوز) عبر نفس الواجهة. لا يُشحن ولا يحفظ شيئًا.
sealed class DummyAesProtector : IDeviceKeyProtector
{
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

    public byte[] Protect(byte[] plain)
    {
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] cipher = new byte[plain.Length];
        byte[] tag = new byte[16];
        using var aes = new AesGcm(_key, 16);
        aes.Encrypt(nonce, plain, cipher, tag);
        return nonce.Concat(tag).Concat(cipher).ToArray();
    }

    public byte[] Unprotect(byte[] protectedBytes)
    {
        byte[] plain = new byte[protectedBytes.Length - 28];
        using var aes = new AesGcm(_key, 16);
        aes.Decrypt(protectedBytes[..12], protectedBytes[28..],
            protectedBytes[12..28], plain);
        return plain;
    }
}
