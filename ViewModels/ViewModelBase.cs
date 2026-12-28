using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SimpleAccountingAppNew.ViewModels
{
    /// <summary>
    /// قاعدة نماذج العرض (MVVM أولي): إشعار تغيير الخصائص فقط،
    /// بلا أي اعتماد على WPF — نفس النموذج يصلح لواجهة ويندوز
    /// اليوم وبوابة ويب لاحقًا. الشاشات تنتقل واحدة واحدة عند
    /// لمسها؛ لا إطار MVVM خارجي ولا حزمة جديدة.
    /// </summary>
    public abstract class ViewModelBase : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged(
            [CallerMemberName] string? propertyName = null)
            => PropertyChanged?.Invoke(
                this, new PropertyChangedEventArgs(propertyName));

        /// <summary>
        /// تعيين مع إشعار عند التغير الفعلي فقط. يعيد true إن تغيرت
        /// القيمة — أساس تفعيل/تعطيل الأوامر لاحقًا دون إشعارات زائدة.
        /// </summary>
        protected bool SetProperty<T>(
            ref T field, T value,
            [CallerMemberName] string? propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
                return false;
            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }
    }
}
