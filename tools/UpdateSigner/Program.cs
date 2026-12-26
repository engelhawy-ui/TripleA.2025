using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

// أداة مفاتيح توقيع تحديثات TRIPLE.A — مراسم وتشغيل.
// التصميم والمراسم والاسترداد: docs/UPDATE-SIGNING-KEYS.md
//
// قواعد لا تُكسر هنا:
// - المفتاح الخاص لا يُكتب إلا مشفرًا بكلمة سر (PBKDF2-HMAC-
//   SHA256 بـ600 ألف دورة + AES-256-GCM)، ولا يُكتب أبدًا
//   داخل أي مستودع git، ولا فوق ملف قائم.
// - مفتاح الجذر لا يوقّع بيانات إصدار، ومفتاح الإصدار لا
//   يوقّع سجل مفاتيح (فصل أدوار على نمط TUF).
// - لا مفاتيح داخل الأداة ولا داخل الريبو؛ كل مفتاح خاص
//   يمرر مساره وقت التشغيل من خارج الريبو والخادم.
//
//   keygen        <root|release> <privatePath> <publicPath>
//   backup        <privatePath> <backupPath>
//   verify-backup <backupPath> <publicPath>
//   fingerprint   <publicPath>
//   keyring       <version> <validDays> <releaseKeyValidDays> <outPath>
//                 <releasePublicPath...> [--revoke <keyId>]...
//   keyring-sign  <rootPrivatePath> <keyringPath> <signaturePath>
//   descriptor    <version> <minVersion> <validDays> <keyringVersion>
//                 <outPath> <assetPath...>
//   sign          <releasePrivatePath> <descriptorPath> <signaturePath>
//   verify        <keyringPath> <keyringSigPath> <descriptorPath>
//                 <descriptorSigPath> <rootPublicPath...>
//
// كلمة السر: مطالبة مقنّعة تفاعليًا. متغير البيئة
// TRIPLEA_SIGNING_PASSPHRASE (وTRIPLEA_BACKUP_PASSPHRASE
// لكلمة سر النسخة الجديدة) للاختبار الآلي فقط — لا يُستخدم
// في إصدار حقيقي لأن بيئة العملية تُقرأ من عمليات أخرى.

const string KeyringPrefix = "TRIPLEA-UPDATE-KEYRING-V1\n";
const string DescriptorPrefix = "TRIPLEA-RELEASE-DESCRIPTOR-V2\n";
const int Pbkdf2Iterations = 600_000;

if (args.Length == 0) return Usage();
try
{
    return args[0] switch
    {
        "keygen" when args.Length == 4 => KeyGen(args[1], args[2], args[3]),
        "backup" when args.Length == 3 => Backup(args[1], args[2]),
        "verify-backup" when args.Length == 3 => VerifyBackup(args[1], args[2]),
        "fingerprint" when args.Length == 2 => Fingerprint(args[1]),
        "keyring" when args.Length >= 6 => Keyring(args),
        "keyring-sign" when args.Length == 4 => KeyringSign(args[1], args[2], args[3]),
        "descriptor" when args.Length >= 7 => Descriptor(args),
        "sign" when args.Length == 4 => Sign(args[1], args[2], args[3]),
        "verify" when args.Length >= 6 => VerifyChain(args),
        _ => Usage(),
    };
}
catch (Exception ex)
{
    Console.Error.WriteLine("خطأ: " + ex.Message);
    return 1;
}

static int Usage()
{
    Console.Error.WriteLine(
        "الاستخدام:\n" +
        "  keygen <root|release> <privatePath> <publicPath>\n" +
        "  backup <privatePath> <backupPath>\n" +
        "  verify-backup <backupPath> <publicPath>\n" +
        "  fingerprint <publicPath>\n" +
        "  keyring <version> <validDays> <releaseKeyValidDays> <outPath> <releasePublicPath...> [--revoke <keyId>]...\n" +
        "  keyring-sign <rootPrivatePath> <keyringPath> <signaturePath>\n" +
        "  descriptor <version> <minVersion> <validDays> <keyringVersion> <outPath> <assetPath...>\n" +
        "  sign <releasePrivatePath> <descriptorPath> <signaturePath>\n" +
        "  verify <keyringPath> <keyringSigPath> <descriptorPath> <descriptorSigPath> <rootPublicPath...>");
    return 2;
}

// ---------- أدوات عامة ----------

static string KeyIdFor(byte[] publicKey)
    => "ed25519-" + Convert.ToHexString(
        SHA256.HashData(publicKey)).ToLowerInvariant()[..16];

static string FingerprintFor(byte[] publicKey)
    => Convert.ToHexString(SHA256.HashData(publicKey)).ToLowerInvariant();

static byte[] Payload(string prefix, byte[] bytes)
{
    byte[] head = Encoding.ASCII.GetBytes(prefix);
    var payload = new byte[head.Length + bytes.Length];
    Buffer.BlockCopy(head, 0, payload, 0, head.Length);
    Buffer.BlockCopy(bytes, 0, payload, head.Length, bytes.Length);
    return payload;
}

static void RefuseInsideGitRepo(string path, string what)
{
    string full = Path.GetFullPath(path);
    string? dir = Path.GetDirectoryName(full);
    while (!string.IsNullOrEmpty(dir))
    {
        if (Directory.Exists(Path.Combine(dir, ".git"))
            || File.Exists(Path.Combine(dir, ".git")))
            throw new InvalidOperationException(
                $"رفض: {what} داخل مستودع git ({dir}). المفتاح الخاص لا يدخل أي مستودع أبدًا؛ اختر مسارًا خارجه تمامًا.");
        dir = Path.GetDirectoryName(dir);
    }
}

static void RefuseExisting(string path, string what)
{
    if (File.Exists(path))
        throw new InvalidOperationException(
            $"رفض: {what} موجود أصلًا ({path}) والأداة لا تكتب فوق مفاتيح أو نسخ. اختر مسارًا جديدًا أو انقل القديم بيدك.");
}

static void WriteJson(string path, object value)
{
    string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
    File.WriteAllText(path,
        JsonSerializer.Serialize(value,
            new JsonSerializerOptions { WriteIndented = true }) + "\n",
        new UTF8Encoding(false));
}

static string ReadPassphrase(string envName, string prompt, bool confirm)
{
    string? fromEnv = Environment.GetEnvironmentVariable(envName);
    if (!string.IsNullOrEmpty(fromEnv))
    {
        Console.Error.WriteLine(
            $"تحذير: كلمة السر من متغير البيئة {envName} (للاختبار الآلي فقط، لا لإصدار حقيقي).");
        return fromEnv;
    }
    if (Console.IsInputRedirected)
    {
        string? line = Console.ReadLine();
        if (string.IsNullOrEmpty(line))
            throw new InvalidOperationException("لم تُدخل كلمة سر.");
        return line;
    }
    string first = ReadMasked(prompt);
    if (confirm)
    {
        string second = ReadMasked("أعد كلمة السر للتأكيد: ");
        if (!string.Equals(first, second, StringComparison.Ordinal))
            throw new InvalidOperationException("كلمتا السر غير متطابقتين، لم يُكتب شيء.");
    }
    return first;
}

static string ReadMasked(string prompt)
{
    Console.Write(prompt);
    var chars = new List<char>();
    while (true)
    {
        ConsoleKeyInfo key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter) break;
        if (key.Key == ConsoleKey.Backspace)
        {
            if (chars.Count > 0) chars.RemoveAt(chars.Count - 1);
            continue;
        }
        if (!char.IsControl(key.KeyChar)) chars.Add(key.KeyChar);
    }
    Console.WriteLine();
    return new string(chars.ToArray());
}

static void RequireStrongPassphrase(string passphrase)
{
    if (passphrase.Length < 16)
        throw new InvalidOperationException(
            "رفض: كلمة سر المفتاح أقصر من 16 حرفًا. استخدم عبارة سر طويلة (5 كلمات فأكثر) لا تُستخدم في أي مكان آخر.");
}

// ---------- تشفير المفتاح الخاص ----------

static byte[] Aad(string keyId, string role)
    => Encoding.UTF8.GetBytes($"triplea-signing-key-v1|{keyId}|{role}|Ed25519");

static object EncryptPrivateKey(
    string keyId, string role, byte[] seed, byte[] publicKey,
    string passphrase)
{
    byte[] salt = RandomNumberGenerator.GetBytes(16);
    byte[] nonce = RandomNumberGenerator.GetBytes(12);
    byte[] key = Rfc2898DeriveBytes.Pbkdf2(
        passphrase, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, 32);
    byte[] ciphertext = new byte[seed.Length];
    byte[] tag = new byte[16];
    using (var aes = new AesGcm(key, tag.Length))
        aes.Encrypt(nonce, seed, ciphertext, tag, Aad(keyId, role));
    CryptographicOperations.ZeroMemory(key);
    return new
    {
        format = "triplea-encrypted-signing-key",
        version = 1,
        keyId,
        algorithm = "Ed25519",
        role,
        publicKeyBase64 = Convert.ToBase64String(publicKey),
        fingerprintSha256 = FingerprintFor(publicKey),
        kdf = new
        {
            name = "PBKDF2-HMAC-SHA256",
            iterations = Pbkdf2Iterations,
            saltBase64 = Convert.ToBase64String(salt),
        },
        cipher = new
        {
            name = "AES-256-GCM",
            nonceBase64 = Convert.ToBase64String(nonce),
            tagBase64 = Convert.ToBase64String(tag),
        },
        ciphertextBase64 = Convert.ToBase64String(ciphertext),
        warning = "مفتاح خاص مشفر لتوقيع تحديثات TRIPLE.A: لا يُرفع لريبو ولا خادم ولا محادثة. كلمة سره في مكان منفصل عنه دائمًا.",
    };
}

static (string KeyId, string Role, byte[] Seed, byte[] PublicKey)
    LoadEncryptedPrivateKey(string path, string passphrase)
{
    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
    JsonElement root = doc.RootElement;
    if (root.TryGetProperty("privateKeyBase64", out _))
        throw new InvalidOperationException(
            "رفض: ملف مفتاح خاص بصيغة نصية غير مشفرة. المفاتيح النصية لا تُستخدم؛ ولّد مفتاحًا مشفرًا بـkeygen وألغِ هذا المفتاح إن كان إنتاجيًا.");
    if (!string.Equals(
            root.GetProperty("format").GetString(),
            "triplea-encrypted-signing-key", StringComparison.Ordinal)
        || root.GetProperty("version").GetInt32() != 1)
        throw new InvalidOperationException("صيغة ملف المفتاح الخاص غير مدعومة.");
    string keyId = root.GetProperty("keyId").GetString() ?? "";
    string role = root.GetProperty("role").GetString() ?? "";
    byte[] publicKey = Convert.FromBase64String(
        root.GetProperty("publicKeyBase64").GetString() ?? "");
    JsonElement kdf = root.GetProperty("kdf");
    int iterations = kdf.GetProperty("iterations").GetInt32();
    if (iterations < 100_000)
        throw new InvalidOperationException("دورات اشتقاق كلمة سر المفتاح أقل من الحد الآمن.");
    byte[] salt = Convert.FromBase64String(
        kdf.GetProperty("saltBase64").GetString() ?? "");
    JsonElement cipher = root.GetProperty("cipher");
    byte[] nonce = Convert.FromBase64String(
        cipher.GetProperty("nonceBase64").GetString() ?? "");
    byte[] tag = Convert.FromBase64String(
        cipher.GetProperty("tagBase64").GetString() ?? "");
    byte[] ciphertext = Convert.FromBase64String(
        root.GetProperty("ciphertextBase64").GetString() ?? "");
    byte[] key = Rfc2898DeriveBytes.Pbkdf2(
        passphrase, salt, iterations, HashAlgorithmName.SHA256, 32);
    byte[] seed = new byte[ciphertext.Length];
    try
    {
        using var aes = new AesGcm(key, tag.Length);
        aes.Decrypt(nonce, ciphertext, tag, seed, Aad(keyId, role));
    }
    catch (CryptographicException)
    {
        throw new InvalidOperationException(
            "تعذر فك المفتاح الخاص: كلمة سر خاطئة أو ملف معبث به.");
    }
    finally
    {
        CryptographicOperations.ZeroMemory(key);
    }
    if (seed.Length != 32)
        throw new InvalidOperationException("طول المفتاح الخاص المفكوك غير صالح.");
    byte[] derivedPublic = new Ed25519PrivateKeyParameters(seed, 0)
        .GeneratePublicKey().GetEncoded();
    if (!CryptographicOperations.FixedTimeEquals(derivedPublic, publicKey)
        || !string.Equals(keyId, KeyIdFor(publicKey),
            StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException(
            "المفتاح الخاص المفكوك لا يطابق مفتاحه العام/معرّفه في الملف؛ الملف غير موثوق.");
    return (keyId, role, seed, publicKey);
}

static (string KeyId, string Role, byte[] PublicKey) LoadPublicKey(string path)
{
    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
    JsonElement root = doc.RootElement;
    byte[] publicKey = Convert.FromBase64String(
        root.GetProperty("publicKeyBase64").GetString() ?? "");
    string keyId = root.GetProperty("keyId").GetString() ?? "";
    string role = root.TryGetProperty("role", out JsonElement r)
        ? r.GetString() ?? "" : "";
    if (publicKey.Length != 32
        || !string.Equals(keyId, KeyIdFor(publicKey),
            StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException(
            $"ملف مفتاح عام غير متسق (معرّف لا يشتق من المفتاح): {path}");
    return (keyId, role, publicKey);
}

static byte[] SignBytes(byte[] seed, byte[] payload)
{
    var signer = new Ed25519Signer();
    signer.Init(true, new Ed25519PrivateKeyParameters(seed, 0));
    signer.BlockUpdate(payload, 0, payload.Length);
    return signer.GenerateSignature();
}

static bool VerifyBytes(byte[] publicKey, byte[] payload, byte[] signature)
{
    try
    {
        var signer = new Ed25519Signer();
        signer.Init(false, new Ed25519PublicKeyParameters(publicKey, 0));
        signer.BlockUpdate(payload, 0, payload.Length);
        return signer.VerifySignature(signature);
    }
    catch { return false; }
}

// ---------- الأوامر ----------

static int KeyGen(string role, string privatePath, string publicPath)
{
    if (role is not ("root" or "release"))
    {
        Console.Error.WriteLine("رفض: الدور root أو release فقط.");
        return 1;
    }
    RefuseInsideGitRepo(privatePath, "المفتاح الخاص");
    RefuseExisting(privatePath, "ملف المفتاح الخاص");
    RefuseExisting(publicPath, "ملف المفتاح العام");
    string passphrase = ReadPassphrase(
        "TRIPLEA_SIGNING_PASSPHRASE",
        $"كلمة سر مفتاح {role} الجديد (عبارة طويلة، لا تُستخدم في مكان آخر): ",
        confirm: true);
    RequireStrongPassphrase(passphrase);

    var generator = new Ed25519KeyPairGenerator();
    generator.Init(new KeyGenerationParameters(new SecureRandom(), 256));
    AsymmetricCipherKeyPair pair = generator.GenerateKeyPair();
    var priv = (Ed25519PrivateKeyParameters)pair.Private;
    var pub = (Ed25519PublicKeyParameters)pair.Public;
    byte[] seed = priv.GetEncoded();
    byte[] publicKey = pub.GetEncoded();
    string keyId = KeyIdFor(publicKey);

    WriteJson(privatePath, EncryptPrivateKey(
        keyId, role, seed, publicKey, passphrase));
    if (!OperatingSystem.IsWindows())
        File.SetUnixFileMode(privatePath,
            UnixFileMode.UserRead | UnixFileMode.UserWrite);
    WriteJson(publicPath, new
    {
        keyId,
        algorithm = "Ed25519",
        role,
        publicKeyBase64 = Convert.ToBase64String(publicKey),
        fingerprintSha256 = FingerprintFor(publicKey),
        createdUtc = DateTime.UtcNow.ToString("o"),
    });
    CryptographicOperations.ZeroMemory(seed);

    Console.WriteLine($"الدور: {role}");
    Console.WriteLine($"keyId: {keyId}");
    Console.WriteLine($"البصمة الكاملة (قارنها في المراسم): {FingerprintFor(publicKey)}");
    Console.WriteLine($"المفتاح العام: {Convert.ToBase64String(publicKey)}");
    Console.WriteLine("المفتاح الخاص كُتب مشفرًا في المسار الممرر فقط. انسخه لنسخته الاحتياطية المشفرة في مكان منفصل، وكلمة سره في مكان ثالث، ثم تحقق من النسخة بـverify-backup.");
    return 0;
}

static int Backup(string privatePath, string backupPath)
{
    RefuseInsideGitRepo(backupPath, "النسخة الاحتياطية للمفتاح");
    RefuseExisting(backupPath, "ملف النسخة الاحتياطية");
    string current = ReadPassphrase(
        "TRIPLEA_SIGNING_PASSPHRASE", "كلمة سر المفتاح الحالية: ",
        confirm: false);
    (string keyId, string role, byte[] seed, byte[] publicKey) =
        LoadEncryptedPrivateKey(privatePath, current);
    string backupPassphrase = ReadPassphrase(
        "TRIPLEA_BACKUP_PASSPHRASE",
        "كلمة سر النسخة الاحتياطية (مختلفة عن كلمة سر الأصل): ",
        confirm: true);
    RequireStrongPassphrase(backupPassphrase);
    if (string.Equals(current, backupPassphrase, StringComparison.Ordinal))
        throw new InvalidOperationException(
            "رفض: كلمة سر النسخة الاحتياطية يجب أن تختلف عن كلمة سر الأصل، وإلا فتسريب واحد يفتح الاثنين.");
    WriteJson(backupPath, EncryptPrivateKey(
        keyId, role, seed, publicKey, backupPassphrase));
    if (!OperatingSystem.IsWindows())
        File.SetUnixFileMode(backupPath,
            UnixFileMode.UserRead | UnixFileMode.UserWrite);
    CryptographicOperations.ZeroMemory(seed);
    Console.WriteLine($"نسخة احتياطية مشفرة كُتبت لمفتاح {keyId} ({role}): {backupPath}");
    Console.WriteLine("تحقق منها الآن بـverify-backup قبل الاعتماد عليها، واحفظها في مكان منفصل فيزيائيًا عن الأصل وعن كلمة سرها.");
    return 0;
}

static int VerifyBackup(string backupPath, string publicPath)
{
    (string expectedId, string expectedRole, byte[] expectedPublic) =
        LoadPublicKey(publicPath);
    string passphrase = ReadPassphrase(
        "TRIPLEA_BACKUP_PASSPHRASE", "كلمة سر النسخة الاحتياطية: ",
        confirm: false);
    (string keyId, string role, byte[] seed, byte[] publicKey) =
        LoadEncryptedPrivateKey(backupPath, passphrase);
    // إثبات حي: توقيع متجه اختبار والتحقق منه بالمفتاح العام
    // المتوقع — نسخة لا توقّع صح ليست نسخة احتياطية
    byte[] probe = Encoding.ASCII.GetBytes("TRIPLEA-BACKUP-RESTORE-TEST-V1");
    bool signs = VerifyBytes(expectedPublic, probe, SignBytes(seed, probe));
    CryptographicOperations.ZeroMemory(seed);
    bool ok = signs
        && string.Equals(keyId, expectedId, StringComparison.OrdinalIgnoreCase)
        && string.Equals(role, expectedRole, StringComparison.Ordinal)
        && CryptographicOperations.FixedTimeEquals(publicKey, expectedPublic);
    Console.WriteLine(ok
        ? $"النسخة الاحتياطية سليمة وقابلة للاسترداد: {keyId} ({role})، بصمة {FingerprintFor(publicKey)}"
        : "النسخة الاحتياطية لا تطابق المفتاح العام المتوقع؛ لا تعتمد عليها.");
    return ok ? 0 : 1;
}

static int Fingerprint(string publicPath)
{
    (string keyId, string role, byte[] publicKey) = LoadPublicKey(publicPath);
    Console.WriteLine($"keyId: {keyId}");
    Console.WriteLine($"الدور: {role}");
    Console.WriteLine($"البصمة الكاملة: {FingerprintFor(publicKey)}");
    Console.WriteLine($"المفتاح العام: {Convert.ToBase64String(publicKey)}");
    return 0;
}

static int Keyring(string[] args)
{
    if (!int.TryParse(args[1], out int version) || version < 1
        || !int.TryParse(args[2], out int validDays)
        || validDays < 1 || validDays > 366
        || !int.TryParse(args[3], out int releaseKeyValidDays)
        || releaseKeyValidDays < 1 || releaseKeyValidDays > validDays)
    {
        Console.Error.WriteLine(
            "رفض: رقم السجل >=1، وصلاحية السجل 1..366 يومًا، وصلاحية مفتاح الإصدار لا تتجاوز صلاحية السجل.");
        return 1;
    }
    string outPath = args[4];
    var releaseKeys = new List<object>();
    var revoked = new List<string>();
    DateTime now = DateTime.UtcNow;
    for (int i = 5; i < args.Length; i++)
    {
        if (args[i] == "--revoke")
        {
            if (++i >= args.Length)
            {
                Console.Error.WriteLine("رفض: --revoke بلا معرّف مفتاح.");
                return 1;
            }
            revoked.Add(args[i]);
            continue;
        }
        (string keyId, string role, byte[] publicKey) = LoadPublicKey(args[i]);
        if (role != "release")
        {
            Console.Error.WriteLine(
                $"رفض: {args[i]} مفتاح {role} لا مفتاح إصدار؛ سجل المفاتيح يأذن بمفاتيح إصدار فقط.");
            return 1;
        }
        if (revoked.Contains(keyId, StringComparer.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine(
                $"رفض: المفتاح {keyId} مأذون وملغي في نفس السجل.");
            return 1;
        }
        releaseKeys.Add(new
        {
            keyId,
            publicKeyBase64 = Convert.ToBase64String(publicKey),
            role = "release",
            notBeforeUtc = now.ToString("o"),
            notAfterUtc = now.AddDays(releaseKeyValidDays).ToString("o"),
        });
    }
    if (releaseKeys.Count == 0 || releaseKeys.Count > 4)
    {
        Console.Error.WriteLine("رفض: يلزم مفتاح إصدار واحد إلى أربعة في السجل.");
        return 1;
    }
    WriteJson(outPath, new
    {
        schemaVersion = 1,
        product = "TRIPLE.A",
        keyringVersion = version,
        issuedUtc = now.ToString("o"),
        expiresUtc = now.AddDays(validDays).ToString("o"),
        releaseKeys,
        revokedKeyIds = revoked,
    });
    Console.WriteLine(
        $"سجل مفاتيح رقم {version} كُتب: {outPath} ({releaseKeys.Count} مفتاح إصدار، {revoked.Count} ملغي، صالح {validDays} يومًا)");
    Console.WriteLine("وقّعه بمفتاحي جذر على الأقل: keyring-sign لكل مفتاح جذر على حدة، كلٌّ من مكان حفظه.");
    return 0;
}

static int KeyringSign(string privatePath, string keyringPath, string sigPath)
{
    string passphrase = ReadPassphrase(
        "TRIPLEA_SIGNING_PASSPHRASE", "كلمة سر مفتاح الجذر: ",
        confirm: false);
    (string keyId, string role, byte[] seed, _) =
        LoadEncryptedPrivateKey(privatePath, passphrase);
    if (role != "root")
        throw new InvalidOperationException(
            "رفض: سجل المفاتيح يوقّعه مفتاح جذر فقط، لا مفتاح إصدار.");
    byte[] keyringBytes = File.ReadAllBytes(keyringPath);
    byte[] signature = SignBytes(seed, Payload(KeyringPrefix, keyringBytes));
    CryptographicOperations.ZeroMemory(seed);

    // إلحاق بتوقيعات الجذر القائمة (استبدال توقيع نفس المفتاح)
    var entries = new List<object>();
    if (File.Exists(sigPath))
    {
        using JsonDocument existing = JsonDocument.Parse(File.ReadAllText(sigPath));
        foreach (JsonElement entry in
                 existing.RootElement.GetProperty("signatures").EnumerateArray())
        {
            if (string.Equals(entry.GetProperty("keyId").GetString(), keyId,
                    StringComparison.OrdinalIgnoreCase))
                continue;
            entries.Add(new
            {
                keyId = entry.GetProperty("keyId").GetString(),
                algorithm = entry.GetProperty("algorithm").GetString(),
                signature = entry.GetProperty("signature").GetString(),
            });
        }
    }
    entries.Add(new
    {
        keyId,
        algorithm = "Ed25519",
        signature = Convert.ToBase64String(signature),
    });
    WriteJson(sigPath, new { signatures = entries });
    Console.WriteLine(
        $"وقّع مفتاح الجذر {keyId} سجل المفاتيح؛ مجموع التوقيعات الآن {entries.Count} (يلزم 2 على الأقل).");
    return 0;
}

static int Descriptor(string[] args)
{
    string version = args[1];
    string minVersion = args[2];
    if (!int.TryParse(args[3], out int validDays)
        || validDays < 1 || validDays > 366
        || !int.TryParse(args[4], out int keyringVersion)
        || keyringVersion < 1)
    {
        Console.Error.WriteLine(
            "رفض: صلاحية البيان 1..366 يومًا ورقم سجل المفاتيح >=1.");
        return 1;
    }
    string outPath = args[5];
    var assets = new List<object>();
    foreach (string assetPath in args.Skip(6))
    {
        var info = new FileInfo(assetPath);
        if (!info.Exists)
        {
            Console.Error.WriteLine("رفض: أصل غير موجود: " + assetPath);
            return 1;
        }
        using FileStream stream = info.OpenRead();
        assets.Add(new
        {
            name = info.Name,
            sha256 = Convert.ToHexString(SHA256.HashData(stream))
                .ToLowerInvariant(),
            size = info.Length,
        });
    }
    DateTime now = DateTime.UtcNow;
    WriteJson(outPath, new
    {
        schemaVersion = 2,
        product = "TRIPLE.A",
        version,
        channel = "stable",
        issuedUtc = now.ToString("o"),
        expiresUtc = now.AddDays(validDays).ToString("o"),
        minVersion,
        keyringVersion,
        assets,
    });
    Console.WriteLine(
        $"بيان الإصدار كُتب: {outPath} ({assets.Count} أصلًا، سجل مفاتيح {keyringVersion}، صالح {validDays} يومًا)");
    return 0;
}

static int Sign(string privatePath, string descriptorPath, string sigPath)
{
    string passphrase = ReadPassphrase(
        "TRIPLEA_SIGNING_PASSPHRASE", "كلمة سر مفتاح الإصدار: ",
        confirm: false);
    (string keyId, string role, byte[] seed, _) =
        LoadEncryptedPrivateKey(privatePath, passphrase);
    if (role != "release")
        throw new InvalidOperationException(
            "رفض: بيان الإصدار يوقّعه مفتاح إصدار فقط؛ مفتاح الجذر لا يوقّع إصدارات أبدًا.");
    byte[] descriptorBytes = File.ReadAllBytes(descriptorPath);
    byte[] signature = SignBytes(
        seed, Payload(DescriptorPrefix, descriptorBytes));
    CryptographicOperations.ZeroMemory(seed);
    WriteJson(sigPath, new
    {
        signatures = new[]
        {
            new
            {
                keyId,
                algorithm = "Ed25519",
                signature = Convert.ToBase64String(signature),
            },
        },
    });
    Console.WriteLine($"وُقّع بيان الإصدار بمفتاح الإصدار {keyId}: {sigPath}");
    return 0;
}

static int VerifyChain(string[] args)
{
    string keyringPath = args[1], keyringSigPath = args[2];
    string descriptorPath = args[3], descriptorSigPath = args[4];
    byte[] keyringBytes = File.ReadAllBytes(keyringPath);
    byte[] descriptorBytes = File.ReadAllBytes(descriptorPath);

    // عتبة الجذر: توقيعان صالحان على الأقل من مفاتيح جذر
    // متميزة من ملفاتها العامة الممررة
    var roots = new Dictionary<string, byte[]>(
        StringComparer.OrdinalIgnoreCase);
    foreach (string rootPath in args.Skip(5))
    {
        (string keyId, string role, byte[] publicKey) = LoadPublicKey(rootPath);
        if (role != "root")
        {
            Console.Error.WriteLine($"رفض: {rootPath} ليس مفتاح جذر.");
            return 1;
        }
        roots[keyId] = publicKey;
    }
    var counted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    using (JsonDocument sigDoc = JsonDocument.Parse(
               File.ReadAllText(keyringSigPath)))
    {
        foreach (JsonElement entry in
                 sigDoc.RootElement.GetProperty("signatures").EnumerateArray())
        {
            string keyId = entry.GetProperty("keyId").GetString() ?? "";
            if (!roots.TryGetValue(keyId, out byte[]? rootPub)
                || counted.Contains(keyId))
                continue;
            byte[] sig = Convert.FromBase64String(
                entry.GetProperty("signature").GetString() ?? "");
            if (VerifyBytes(rootPub, Payload(KeyringPrefix, keyringBytes), sig))
                counted.Add(keyId);
        }
    }
    if (counted.Count < 2)
    {
        Console.Error.WriteLine(
            $"رفض: سجل المفاتيح يحمل {counted.Count} توقيع جذر صالحًا ويلزم 2 على الأقل.");
        return 1;
    }

    using JsonDocument keyringDoc = JsonDocument.Parse(
        Encoding.UTF8.GetString(keyringBytes));
    JsonElement keyring = keyringDoc.RootElement;
    int keyringVersion = keyring.GetProperty("keyringVersion").GetInt32();
    var revoked = keyring.GetProperty("revokedKeyIds").EnumerateArray()
        .Select(e => e.GetString() ?? "")
        .ToHashSet(StringComparer.OrdinalIgnoreCase);
    var authorized = new Dictionary<string, byte[]>(
        StringComparer.OrdinalIgnoreCase);
    var authorizedWindows = new Dictionary<string, (DateTime, DateTime)>(
        StringComparer.OrdinalIgnoreCase);
    foreach (JsonElement key in
             keyring.GetProperty("releaseKeys").EnumerateArray())
    {
        string id = key.GetProperty("keyId").GetString() ?? "";
        authorized[id] = Convert.FromBase64String(
            key.GetProperty("publicKeyBase64").GetString() ?? "");
        authorizedWindows[id] = (
            key.GetProperty("notBeforeUtc").GetDateTime(),
            key.GetProperty("notAfterUtc").GetDateTime());
    }

    using JsonDocument descriptorDoc = JsonDocument.Parse(
        Encoding.UTF8.GetString(descriptorBytes));
    if (descriptorDoc.RootElement.GetProperty("keyringVersion").GetInt32()
        != keyringVersion)
    {
        Console.Error.WriteLine("رفض: بيان الإصدار مربوط برقم سجل مفاتيح مختلف.");
        return 1;
    }
    using JsonDocument descSigDoc = JsonDocument.Parse(
        File.ReadAllText(descriptorSigPath));
    JsonElement[] entries = descSigDoc.RootElement
        .GetProperty("signatures").EnumerateArray().ToArray();
    if (entries.Length != 1)
    {
        Console.Error.WriteLine("رفض: بيان الإصدار يجب أن يحمل توقيعًا واحدًا.");
        return 1;
    }
    string signerId = entries[0].GetProperty("keyId").GetString() ?? "";
    if (revoked.Contains(signerId)
        || !authorized.TryGetValue(signerId, out byte[]? releasePub))
    {
        Console.Error.WriteLine(
            $"رفض: موقّع البيان {signerId} غير مأذون أو ملغي في سجل المفاتيح.");
        return 1;
    }
    // البيان كله داخل عمر مفتاح الإصدار وصلاحية السجل،
    // وإلا سيرفضه العميل المسلّح — اكتشف ذلك قبل النشر
    DateTime descriptorIssued = descriptorDoc.RootElement
        .GetProperty("issuedUtc").GetDateTime();
    DateTime descriptorExpires = descriptorDoc.RootElement
        .GetProperty("expiresUtc").GetDateTime();
    (DateTime notBefore, DateTime notAfter) = authorizedWindows[signerId];
    DateTime keyringExpires = keyring.GetProperty("expiresUtc").GetDateTime();
    if (descriptorIssued < notBefore.AddDays(-1)
        || descriptorExpires > notAfter
        || descriptorExpires > keyringExpires)
    {
        Console.Error.WriteLine(
            "رفض: صلاحية بيان الإصدار تتجاوز عمر مفتاح الإصدار أو سجل المفاتيح؛ جدّد السجل أو قصّر صلاحية البيان.");
        return 1;
    }
    byte[] descSig = Convert.FromBase64String(
        entries[0].GetProperty("signature").GetString() ?? "");
    bool ok = VerifyBytes(
        releasePub, Payload(DescriptorPrefix, descriptorBytes), descSig);
    Console.WriteLine(ok
        ? $"سلسلة الثقة سليمة: سجل مفاتيح {keyringVersion} بعتبة جذر {counted.Count}، وبيان موقّع بمفتاح إصدار مأذون {signerId}."
        : "رفض: توقيع بيان الإصدار لا يطابق محتواه.");
    return ok ? 0 : 1;
}
