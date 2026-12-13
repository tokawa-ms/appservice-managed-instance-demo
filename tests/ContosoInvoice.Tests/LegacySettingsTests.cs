using System;
using ContosoInvoice.Web.Legacy;
using Microsoft.Win32;
using Xunit;

namespace ContosoInvoice.Tests
{
    public sealed class LegacySettingsTests : IDisposable
    {
        private readonly string _path = @"SOFTWARE\ContosoInvoiceTests\" + Guid.NewGuid().ToString("N");
        private readonly RegistryKey _key;

        public LegacySettingsTests()
        {
            _key = Registry.CurrentUser.CreateSubKey(_path);
            _key.SetValue("IssuerName", "Test issuer");
            _key.SetValue("IssuerRegistrationNo", "T1234567890123");
            _key.SetValue("DbConnectionString", "test only");
            _key.SetValue("MaxLinesPerInvoice", 6, RegistryValueKind.DWord);
        }

        [Fact]
        public void Reads_required_values_using_registry_types()
        {
            var settings = LegacySettings.ReadSettings(_key);
            Assert.Equal("Test issuer", settings.Name);
            Assert.Equal(6, settings.MaxLinesPerInvoice);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("10")]
        [InlineData(0)]
        [InlineData(-1)]
        public void Rejects_missing_wrong_type_or_nonpositive_line_limit(object value)
        {
            _key.DeleteValue("MaxLinesPerInvoice");
            if (value != null) _key.SetValue("MaxLinesPerInvoice", value);

            Assert.Throws<LegacyDependencyException>(() => LegacySettings.ReadSettings(_key));
        }

        [Fact]
        public void Rejects_empty_required_value_even_when_name_exists()
        {
            _key.SetValue("IssuerName", "");
            Assert.Throws<LegacyDependencyException>(() => LegacySettings.ReadSettings(_key));
        }

        public void Dispose()
        {
            _key.Dispose();
            Registry.CurrentUser.DeleteSubKeyTree(_path);
        }
    }
}
