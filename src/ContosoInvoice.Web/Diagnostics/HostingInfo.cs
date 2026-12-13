using System;
using System.Globalization;
using System.Security.Principal;
using Microsoft.Win32;

namespace ContosoInvoice.Web.Diagnostics
{
    /// <summary>このアプリが動いているホストの情報。ダッシュボードの環境カードに表示する。</summary>
    public sealed class HostingInfo
    {
        public string Kind { get; set; }
        public string Label { get; set; }
        public string SiteName { get; set; }
        public string ComputerName { get; set; }
        public string InstanceId { get; set; }
        public string Sku { get; set; }
        public string Region { get; set; }
        public string OperatingSystem { get; set; }
        public string NetFramework { get; set; }
        public string Process { get; set; }
        public string Identity { get; set; }
        public string TimeZone { get; set; }
        public string CompareUrl { get; set; }
        public string StorageMountType { get; set; }

        public static HostingInfo Current()
        {
            var siteName = Env("WEBSITE_SITE_NAME");
            var kind = Env("CONTOSO_HOSTING_KIND") ?? (siteName == null ? "local" : "app-service");
            var instanceId = Env("WEBSITE_INSTANCE_ID");

            return new HostingInfo
            {
                Kind = kind,
                Label = Env("CONTOSO_HOSTING_LABEL") ?? DefaultLabel(kind),
                SiteName = siteName,
                ComputerName = Environment.MachineName,
                InstanceId = instanceId == null ? null : instanceId.Substring(0, Math.Min(12, instanceId.Length)),
                Sku = Env("WEBSITE_SKU"),
                Region = Env("REGION_NAME"),
                OperatingSystem = OperatingSystemName(),
                NetFramework = NetFrameworkVersion(),
                Process = (Environment.Is64BitProcess ? UiText.T("64 ビット", "64-bit") : UiText.T("32 ビット", "32-bit")) + " / CLR " + Environment.Version,
                Identity = CurrentIdentity(),
                TimeZone = TimeZoneInfo.Local.Id,
                CompareUrl = Env("CONTOSO_COMPARE_URL"),
                StorageMountType = Env("CONTOSO_STORAGE_MOUNT_TYPE"),
            };
        }

        private static string DefaultLabel(string kind)
        {
            switch (kind)
            {
                case "managed-instance":
                    return "App Service Managed Instance";
                case "standard":
                case "app-service":
                    return "App Service (Windows)";
                default:
                    return UiText.T("ローカル開発環境", "Local development");
            }
        }

        private static string Env(string name)
        {
            var value = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        private static string OperatingSystemName()
        {
            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var key = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (key != null)
                    {
                        var product = key.GetValue("ProductName") as string;
                        var build = key.GetValue("CurrentBuild") as string;
                        var ubr = key.GetValue("UBR");
                        return string.Format(CultureInfo.InvariantCulture, "{0} (build {1}{2})", product, build, ubr == null ? string.Empty : "." + ubr);
                    }
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
            }

            return Environment.OSVersion.VersionString;
        }

        private static string NetFrameworkVersion()
        {
            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var key = hklm.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                {
                    var release = key == null ? null : key.GetValue("Release") as int?;
                    if (release.HasValue)
                    {
                        var name = release >= 533320 ? "4.8.1" : release >= 528040 ? "4.8" : release >= 461808 ? "4.7.2" : "4.x";
                        return name + " (release " + release.Value.ToString(CultureInfo.InvariantCulture) + ")";
                    }
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
            }

            return "CLR " + Environment.Version;
        }

        private static string CurrentIdentity()
        {
            try
            {
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    return identity.Name;
                }
            }
            catch (System.Security.SecurityException)
            {
                return Environment.UserName;
            }
        }
    }
}
