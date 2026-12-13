using ContosoInvoice.Web;
using Xunit;

namespace ContosoInvoice.Tests
{
    public class UiTextTests
    {
        [Theory]
        [InlineData("en", true)]
        [InlineData(" EN ", true)]
        [InlineData("ja", false)]
        [InlineData("en-US", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void Only_en_switches_the_ui_to_english(string value, bool expected)
        {
            Assert.Equal(expected, UiText.IsEnglishValue(value));
        }

        [Fact]
        public void Japanese_is_the_default_when_the_setting_is_missing()
        {
            Assert.False(UiText.IsEnglish);
            Assert.Equal("ja", UiText.Lang);
            Assert.Equal("invoice-jp", UiText.InvoiceTemplate);
        }
    }
}