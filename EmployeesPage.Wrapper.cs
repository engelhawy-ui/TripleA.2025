// EmployeesPage.Wrapper.cs
// [W6 — Shell conversion] Thin standalone Window wrapper: the screen
// itself is EmployeesPageContent (hostable inside the Shell); this wrapper keeps
// every existing entry point working unchanged (new EmployeesPage(...) +
// Show/ShowDialog/Owner, WindowStateService transitions, title/size).
using System;
using System.Collections.Generic;
using System.Windows;
using SimpleAccountingAppNew.Models;
using SimpleAccountingAppNew.Views;

namespace SimpleAccountingAppNew
{
    public partial class EmployeesPage : Window
    {
        public EmployeesPageContent HostedContent { get; }

        public EmployeesPage(int? preselectedEmployeeId = null)
        {
            InitializeComponent();
            HostedContent = new EmployeesPageContent(preselectedEmployeeId);
            Content = HostedContent;
            HostedContent.AttachStandaloneDirtyGuard(this);
            Closed += (_, _) => HostedContent.OnHostClosing();
        }

        // يبقى متاحًا على الاسم الأصلي كما تستخدمه الاختبارات القائمة.
        internal static List<Employee> FilterEmployees(
            IEnumerable<Employee> employees, string? query) =>
            EmployeesPageContent.FilterEmployees(employees, query);
    }
}
