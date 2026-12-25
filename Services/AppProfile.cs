using System;
using System.IO;
using System.Linq;

namespace SimpleAccountingAppNew.Services
{
    public enum AppProfileKind { Real, Trial }

    /// <summary>
    /// هوية عملية البرنامج ومساراتها. الحقيقي يبقي المسارات
    /// التاريخية حرفيًا؛ التجريبي جذر محلي واحد منفصل وكل
    /// كتاباته داخله. بروفايل غير معروف فشل مغلق، لا رجوع
    /// صامت للحقيقي.
    /// </summary>
    public static class AppProfile
    {
        public const string TrialArgument = "--trial";
        public const string RealLocalRootName = "TripleA_UserData";
        public const string TrialLocalRootName = "TripleA_TrialData";

        private static readonly Lazy<AppProfileKind> CurrentLazy =
            new(() => Parse(Environment.GetCommandLineArgs().Skip(1),
                Environment.GetEnvironmentVariable("TRIPLEA_PROFILE")));

        public static AppProfileKind Current => CurrentLazy.Value;
        public static bool IsTrial => Current == AppProfileKind.Trial;
        public static string LocalRootName => IsTrial
            ? TrialLocalRootName : RealLocalRootName;
        public static string LocalRoot => Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData),
            LocalRootName);
        public static string RealLocalRoot => Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData),
            RealLocalRootName);
        public static string TrialLocalRoot => Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData),
            TrialLocalRootName);

        public static AppProfileKind Parse(
            System.Collections.Generic.IEnumerable<string> args,
            string? environmentProfile)
        {
            var list = args.ToList();
            var namedAll = list.Where(a =>
                a.StartsWith("--profile=", StringComparison.OrdinalIgnoreCase))
                .Select(a => a["--profile=".Length..]).ToList();
            if (namedAll.Count > 1)
                throw new InvalidOperationException(
                    "تعارض في بروفايل التشغيل. توقف البرنامج ولم يفتح بيانات المكتب الحقيقية.");
            string? value = namedAll.FirstOrDefault() ?? environmentProfile;
            if (list.Contains(TrialArgument))
            {
                if (!string.IsNullOrWhiteSpace(value)
                    && !value.Equals("trial", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        "تعارض في بروفايل التشغيل. توقف البرنامج ولم يفتح بيانات المكتب الحقيقية.");
                return AppProfileKind.Trial;
            }
            if (string.IsNullOrWhiteSpace(value)
                || value.Equals("real", StringComparison.OrdinalIgnoreCase))
                return AppProfileKind.Real;
            if (value.Equals("trial", StringComparison.OrdinalIgnoreCase))
                return AppProfileKind.Trial;
            throw new InvalidOperationException(
                $"بروفايل تشغيل غير معروف: {value}. توقف البرنامج ولم يفتح بيانات المكتب الحقيقية.");
        }

        public static string LocalPath(params string[] parts) =>
            Path.Combine(new[] { LocalRoot }.Concat(parts).ToArray());

        /// <summary>مسار Roaming التاريخي للحقيقي، وداخل جذر التجريبي للتجريبي.</summary>
        public static string RoamingPath(string rootName, params string[] parts) =>
            IsTrial
                ? LocalPath(new[] { "Roaming", rootName }.Concat(parts).ToArray())
                : Path.Combine(new[]
                    {
                        Environment.GetFolderPath(
                            Environment.SpecialFolder.ApplicationData),
                        rootName
                    }.Concat(parts).ToArray());

        public static string DocumentsPath(string rootName, params string[] parts) =>
            IsTrial
                ? LocalPath(new[] { "Documents", rootName }.Concat(parts).ToArray())
                : Path.Combine(new[]
                    {
                        Environment.GetFolderPath(
                            Environment.SpecialFolder.MyDocuments),
                        rootName
                    }.Concat(parts).ToArray());

        public static void ThrowIfTrial(string operation)
        {
            if (IsTrial)
                throw new InvalidOperationException(
                    $"العملية «{operation}» معطلة صراحة في النسخة التجريبية؛ لم يتم أي اتصال أو كتابة خارج بيانات التجربة.");
        }

        public static string InitialDirectory => IsTrial
            ? LocalRoot
            : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        public static string TempRoot => IsTrial
            ? LocalPath("Temp") : Path.GetTempPath();
        public static string RegistryRoot => IsTrial
            ? @"Software\TripleA-Trial" : @"Software\TripleA";
        public static string LoginRegistryPath => IsTrial
            ? @"Software\SimpleAccountingApp-Trial\Login"
            : @"Software\SimpleAccountingApp\Login";
        public static string MutexName => IsTrial
            ? "TripleA_Trial_SingleInstance" : "TripleA_SingleInstance";
        public static string WindowSuffix => IsTrial
            ? " — نسخة تجريبية" : string.Empty;
    }
}
