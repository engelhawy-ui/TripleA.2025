using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

// أداة توقيع إصدارات TRIPLE.A (مرحلة أ) — مراسم المفاتيح
// وتوقيع بيان الإصدار. لا مفاتيح داخل الأداة ولا داخل الريبو:
// المفتاح الخاص ملف يمرر مساره من خارج الريبو، والأداة ترفض
// الكتابة فوق مفتاح قائم. التفاصيل: docs/UPDATE-SECURITY-PHASE-A.md
//
//   keygen     <privateKeyPath> <publicKeyPath>
//   descriptor <version> <minVersion> <validDays> <outPath> <assetPath...>
//   sign       <privateKeyPath> <descriptorPath> <signaturePath>
//   verify     <publicKeyPath> <descriptorPath> <signaturePath>

if (args.Length == 0) return Usage();
try
{
    return args[0] switch
    {
        "keygen" when args.Length == 3 => KeyGen(args[1], args[2]),
        "descriptor" when args.Length >= 6 => Descriptor(args),
        "sign" when args.Length == 4 => Sign(args[1], args[2], args[3]),
        "verify" when args.Length == 4 => Verify(args[1], args[2], args[3]),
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
        "  keygen <privateKeyPath> <publicKeyPath>\n" +
        "  descriptor <version> <minVersion> <validDays> <outPath> <assetPath...>\n" +
        "  sign <privateKeyPath> <descriptorPath> <signaturePath>\n" +
        "  verify <publicKeyPath> <descriptorPath> <signaturePath>");
    return 2;
}

static string KeyIdFor(byte[] publicKey)
    => "ed25519-" + Convert.ToHexString(
        SHA256.HashData(publicKey)).ToLowerInvariant()[..16];

static int KeyGen(string privatePath, string publicPath)
{
    if (File.Exists(privatePath) || File.Exists(publicPath))
    {
        Console.Error.WriteLine(
            "رفض: ملف مفتاح موجود أصلًا، والأداة لا تكتب فوق مفاتيح. " +
            "اختر مسارًا جديدًا أو انقل القديم بيدك.");
        return 1;
    }
    var generator = new Ed25519KeyPairGenerator();
    generator.Init(new KeyGenerationParameters(new SecureRandom(), 256));
    AsymmetricCipherKeyPair pair = generator.GenerateKeyPair();
    var priv = (Ed25519PrivateKeyParameters)pair.Private;
    var pub = (Ed25519PublicKeyParameters)pair.Public;
    string keyId = KeyIdFor(pub.GetEncoded());

    var privateJson = new
    {
        keyId,
        algorithm = "Ed25519",
        privateKeyBase64 = Convert.ToBase64String(priv.GetEncoded()),
        publicKeyBase64 = Convert.ToBase64String(pub.GetEncoded()),
        warning = "مفتاح خاص لتوقيع إصدارات TRIPLE.A: لا يُرفع لريبو ولا خادم ولا محادثة. نسخة احتياطية مشفرة عند الباشمهندس فقط.",
    };
    var publicJson = new
    {
        keyId,
        algorithm = "Ed25519",
        publicKeyBase64 = Convert.ToBase64String(pub.GetEncoded()),
    };
    File.WriteAllText(privatePath,
        JsonSerializer.Serialize(privateJson, new JsonSerializerOptions { WriteIndented = true }),
        new UTF8Encoding(false));
    File.WriteAllText(publicPath,
        JsonSerializer.Serialize(publicJson, new JsonSerializerOptions { WriteIndented = true }),
        new UTF8Encoding(false));
    if (!OperatingSystem.IsWindows())
        File.SetUnixFileMode(privatePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);

    Console.WriteLine($"keyId: {keyId}");
    Console.WriteLine($"المفتاح العام (يُضمَّن في البرنامج): {publicJson.publicKeyBase64}");
    Console.WriteLine("المفتاح الخاص كُتب في المسار الممرر فقط. انقله لنسخته الاحتياطية المشفرة واحذف أي نسخة عابرة.");
    return 0;
}

static int Descriptor(string[] args)
{
    string version = args[1];
    string minVersion = args[2];
    if (!int.TryParse(args[3], out int validDays) || validDays <= 0 || validDays > 366)
    {
        Console.Error.WriteLine("رفض: مدة صلاحية البيان بالأيام بين 1 و366.");
        return 1;
    }
    string outPath = args[4];
    var assets = new List<object>();
    foreach (string assetPath in args.Skip(5))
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
            sha256 = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(),
            size = info.Length,
        });
    }
    DateTime now = DateTime.UtcNow;
    var descriptor = new
    {
        schemaVersion = 1,
        version,
        channel = "stable",
        issuedUtc = now.ToString("o"),
        expiresUtc = now.AddDays(validDays).ToString("o"),
        minVersion,
        assets,
    };
    // UTF-8 بلا BOM وبنهاية سطر ثابتة: التوقيع على هذه البايتات حرفيًا
    File.WriteAllText(outPath,
        JsonSerializer.Serialize(descriptor, new JsonSerializerOptions { WriteIndented = true }) + "\n",
        new UTF8Encoding(false));
    Console.WriteLine($"بيان الإصدار كُتب: {outPath} ({assets.Count} أصلًا، صالح {validDays} يومًا)");
    return 0;
}

static (string KeyId, byte[] PrivateKey, byte[] PublicKey) LoadPrivate(string path)
{
    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
    JsonElement root = doc.RootElement;
    return (
        root.GetProperty("keyId").GetString() ?? "",
        Convert.FromBase64String(root.GetProperty("privateKeyBase64").GetString() ?? ""),
        Convert.FromBase64String(root.GetProperty("publicKeyBase64").GetString() ?? ""));
}

static int Sign(string privatePath, string descriptorPath, string signaturePath)
{
    (string keyId, byte[] privateKey, _) = LoadPrivate(privatePath);
    byte[] descriptorBytes = File.ReadAllBytes(descriptorPath);
    var signer = new Ed25519Signer();
    signer.Init(true, new Ed25519PrivateKeyParameters(privateKey, 0));
    signer.BlockUpdate(descriptorBytes, 0, descriptorBytes.Length);
    byte[] signature = signer.GenerateSignature();
    var envelope = new
    {
        keyId,
        algorithm = "Ed25519",
        signature = Convert.ToBase64String(signature),
    };
    File.WriteAllText(signaturePath,
        JsonSerializer.Serialize(envelope, new JsonSerializerOptions { WriteIndented = true }) + "\n",
        new UTF8Encoding(false));
    Console.WriteLine($"وُقّع بيان الإصدار بمفتاح {keyId}: {signaturePath}");
    return 0;
}

static int Verify(string publicPath, string descriptorPath, string signaturePath)
{
    using JsonDocument pubDoc = JsonDocument.Parse(File.ReadAllText(publicPath));
    string keyId = pubDoc.RootElement.GetProperty("keyId").GetString() ?? "";
    byte[] publicKey = Convert.FromBase64String(
        pubDoc.RootElement.GetProperty("publicKeyBase64").GetString() ?? "");
    using JsonDocument sigDoc = JsonDocument.Parse(File.ReadAllText(signaturePath));
    string sigKeyId = sigDoc.RootElement.GetProperty("keyId").GetString() ?? "";
    byte[] signature = Convert.FromBase64String(
        sigDoc.RootElement.GetProperty("signature").GetString() ?? "");
    if (!string.Equals(keyId, sigKeyId, StringComparison.OrdinalIgnoreCase))
    {
        Console.Error.WriteLine($"رفض: التوقيع بمفتاح {sigKeyId} لا بالمفتاح العام {keyId}.");
        return 1;
    }
    byte[] descriptorBytes = File.ReadAllBytes(descriptorPath);
    var signer = new Ed25519Signer();
    signer.Init(false, new Ed25519PublicKeyParameters(publicKey, 0));
    signer.BlockUpdate(descriptorBytes, 0, descriptorBytes.Length);
    bool ok = signer.VerifySignature(signature);
    Console.WriteLine(ok
        ? $"التوقيع صحيح بمفتاح {keyId}."
        : "التوقيع غير صحيح: البيان عُبث به أو التوقيع لبيان آخر.");
    return ok ? 0 : 1;
}
