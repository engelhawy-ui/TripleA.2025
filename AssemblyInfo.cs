using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;

// رقم النسخة الرقمي 2.16.10، ويُعرض للمستخدم بصيغة v02.16.10
// (version.json يحمل صيغة العرض، والمقارنة في التحديث رقمية).
[assembly: AssemblyVersion("2.16.10.0")]
[assembly: AssemblyFileVersion("2.16.10.0")]
[assembly: AssemblyInformationalVersion("v02.16.10")]

[assembly: ThemeInfo(
    ResourceDictionaryLocation.None,            //where theme specific resource dictionaries are located
                                                //(used if a resource is not found in the page,
                                                // or application resource dictionaries)
    ResourceDictionaryLocation.SourceAssembly   //where the generic resource dictionary is located
                                                //(used if a resource is not found in the page,
                                                // app, or any theme specific resource dictionaries)
)]

[assembly: InternalsVisibleTo("SimpleAccountingAppNew.Tests")]
