using System.Windows;
using System.Windows.Controls;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Views
{
    public class ContractTypeTemplateSelector : DataTemplateSelector
    {
        public DataTemplate? LandLicenseTemplate { get; set; }
        public DataTemplate? SupervisionTemplate { get; set; }

        public override DataTemplate? SelectTemplate(object item, DependencyObject container)
        {
            if (item is LandLicenseContract)
                return LandLicenseTemplate;

            if (item is SupervisionContract)
                return SupervisionTemplate;

            return null;
        }
    }
}
