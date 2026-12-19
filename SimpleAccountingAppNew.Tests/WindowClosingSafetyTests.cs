using System;
using SimpleAccountingAppNew.Services;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// سلامة الإغلاق: بلاغا «خطأ في البرنامج: تعذر إتمام عملية
    /// في الخلفية» عند الخروج من العقود المهنية ومتابعة المواقع
    /// كانا AggregateException غير ملاحظة سببها Show/Close على
    /// نافذة تُغلق. التمييز يجب أن يبتلع هذا وحده — لا خطأ
    /// حقيقيًا بجانبه ولا InvalidOperationException آخر.
    /// </summary>
    public class WindowClosingSafetyTests
    {
        private const string WpfClosingMessage =
            "Cannot set Visibility to Visible or call Show, " +
            "ShowDialog, Close, or WindowInteropHelper.EnsureHandle " +
            "while a Window is closing.";

        [Fact]
        public void Benign_ExactWpfClosingException()
        {
            Assert.True(WindowClosingLogic.IsBenignClosingException(
                new InvalidOperationException(WpfClosingMessage)));
        }

        [Fact]
        public void Benign_AggregateOfOnlyClosingExceptions()
        {
            // شكل البلاغ الفعلي: Aggregate من مهمة غير ملاحظة
            var aggregate = new AggregateException(
                "Task's exception(s) were not observed either by " +
                "Waiting on the Task or accessing its Exception property.",
                new InvalidOperationException(WpfClosingMessage));

            Assert.True(WindowClosingLogic.IsBenignClosingException(
                aggregate));
        }

        [Fact]
        public void NotBenign_AggregateWithRealErrorBesideClosing()
        {
            var aggregate = new AggregateException(
                new InvalidOperationException(WpfClosingMessage),
                new NullReferenceException("real bug"));

            Assert.False(WindowClosingLogic.IsBenignClosingException(
                aggregate));
        }

        [Fact]
        public void NotBenign_OtherInvalidOperation()
        {
            Assert.False(WindowClosingLogic.IsBenignClosingException(
                new InvalidOperationException(
                    "Collection was modified; enumeration may not execute.")));
        }

        [Fact]
        public void NotBenign_SameMessageWrongType()
        {
            // الرسالة وحدها لا تكفي: النوع جزء من التمييز
            Assert.False(WindowClosingLogic.IsBenignClosingException(
                new Exception(WpfClosingMessage)));
        }

        [Fact]
        public void NotBenign_NullAndEmptyAggregate()
        {
            Assert.False(WindowClosingLogic.IsBenignClosingException(null));
            Assert.False(WindowClosingLogic.IsBenignClosingException(
                new AggregateException()));
        }
    }
}
