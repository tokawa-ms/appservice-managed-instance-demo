using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Fabrikam.ReportWriter
{
    /// <summary>
    /// サーバー ライセンスはインストーラーが作成するレジストリ キーに格納される前提。
    /// HKLM\SOFTWARE\Fabrikam\ReportWriter\LicenseKey (REG_SZ)
    /// </summary>
    internal static class LicenseManager
    {
        internal const string RegistryPath = @"SOFTWARE\Fabrikam\ReportWriter";
        internal const string ValueName = "LicenseKey";

        private static readonly Regex KeyFormat = new Regex(@"^FRW-[0-9A-Z]{4}(-[0-9A-Z]{4}){3}$", RegexOptions.CultureInvariant);

        internal static string ReadLicenseKey()
        {
            using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = hklm.OpenSubKey(RegistryPath))
            {
                return key == null ? null : key.GetValue(ValueName) as string;
            }
        }

        internal static bool IsValidFormat(string licenseKey)
        {
            return licenseKey != null && KeyFormat.IsMatch(licenseKey.Trim());
        }

        internal static string Mask(string licenseKey)
        {
            if (!IsValidFormat(licenseKey))
            {
                return "(invalid)";
            }

            var key = licenseKey.Trim();
            return key.Substring(0, 8) + "-****-****-" + key.Substring(key.Length - 4);
        }
    }
}
