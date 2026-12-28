// أنواع فقرات العقد المهني.
// نُقلت حرفيًا من ملف الشاشة — أنواع مستند لا واجهة.
using Microsoft.EntityFrameworkCore;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace SimpleAccountingAppNew
{
    /// <summary>نوع فقرة العقد — يحدد التنسيق فقط، لا النص.</summary>
    internal enum ContractParagraphKind
    {
        Title,
        Centered,
        Heading,
        Body,
        ListItem,
        Divider
    }

    /// <summary>فقرة عقد واحدة من المصدر النصي الواحد.</summary>
    internal sealed record ContractParagraph(
        string Text,
        ContractParagraphKind Kind = ContractParagraphKind.Body);
}
