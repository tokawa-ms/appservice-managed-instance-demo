using System;
using System.Collections.Generic;
using System.Configuration;
using Microsoft.Win32;

namespace ContosoInvoice.Web.Legacy
{
    public sealed class RegistryValueInfo
    {
        public string Name { get; set; }
        public string Kind { get; set; }
        public string Display { get; set; }
        public bool IsSecret { get; set; }
    }

    /// <summary>
    /// 発行元情報は 2009 年の導入時からサーバーのレジストリに置いている。
    /// オンプレミスでは導入手順書に沿って regedit で設定していた値。
    /// </summary>
    public static class LegacySettings
    {
        private static readonly string[] SecretMarkers = { "ConnectionString", "Password", "Secret", "LicenseKey" };

        public static string KeyPath
        {
            get { return ConfigurationManager.AppSettings["Invoice:RegistryKey"] ?? @"SOFTWARE\Contoso\InvoiceSystem"; }
        }

        public static string DisplayPath
        {
            get { return @"HKLM\" + KeyPath; }
        }

        public static IssuerSettings Load()
        {
            using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = hklm.OpenSubKey(KeyPath))
            {
                if (key == null)
                {
                    throw new LegacyDependencyException(UiText.IsEnglish ? "The registry key " + DisplayPath + " does not exist." : "レジストリ キー " + DisplayPath + " が存在しません。");
                }

                return ReadSettings(key);
            }
        }

        internal static IssuerSettings ReadSettings(RegistryKey key)
        {
            return new IssuerSettings
            {
                Name = RequiredString(key, "IssuerName"),
                RegistrationNumber = RequiredString(key, "IssuerRegistrationNo"),
                Address = key.GetValue("IssuerAddress") as string ?? string.Empty,
                Phone = key.GetValue("IssuerPhone") as string ?? string.Empty,
                BankAccount = key.GetValue("BankAccount") as string ?? string.Empty,
                DbConnectionString = RequiredString(key, "DbConnectionString"),
                MaxLinesPerInvoice = RequiredPositiveDword(key, "MaxLinesPerInvoice"),
            };
        }

        /// <summary>ダッシュボード表示用に、キー配下の値を (秘密値はマスクして) 列挙する。キーが無ければ null。</summary>
        public static IList<RegistryValueInfo> ReadAll(string keyPath)
        {
            using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = hklm.OpenSubKey(keyPath))
            {
                if (key == null)
                {
                    return null;
                }

                var result = new List<RegistryValueInfo>();
                foreach (var name in key.GetValueNames())
                {
                    var kind = key.GetValueKind(name);
                    var value = key.GetValue(name);
                    var secret = IsSecretName(name);
                    result.Add(new RegistryValueInfo
                    {
                        Name = string.IsNullOrEmpty(name) ? UiText.T("(既定)", "(Default)") : name,
                        Kind = KindName(kind),
                        Display = secret ? Mask(Convert.ToString(value)) : Convert.ToString(value),
                        IsSecret = secret,
                    });
                }

                result.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
                return result;
            }
        }

        public static bool IsSecretName(string name)
        {
            foreach (var marker in SecretMarkers)
            {
                if (name.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        public static string Mask(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return UiText.T("(空)", "(empty)");
            }

            var tail = value.Length > 12 ? value.Substring(value.Length - 4) : string.Empty;
            return "●●●●●●●●" + tail + "  (" + value.Length + UiText.T(" 文字)", " chars)");
        }

        private static string RequiredString(RegistryKey key, string name)
        {
            var value = key.GetValue(name) as string;
            if (string.IsNullOrEmpty(value))
            {
                throw new LegacyDependencyException(UiText.IsEnglish
                    ? "The registry value " + DisplayPath + @"\" + name + " is not set."
                    : "レジストリ値 " + DisplayPath + @"\" + name + " が設定されていません。");
            }

            return value;
        }

        private static int RequiredPositiveDword(RegistryKey key, string name)
        {
            var value = key.GetValue(name);
            if (!(value is int) || (int)value <= 0)
            {
                throw new LegacyDependencyException(UiText.IsEnglish
                    ? "The registry value " + DisplayPath + @"\" + name + " must be a positive REG_DWORD."
                    : "レジストリ値 " + DisplayPath + @"\" + name + " は正の REG_DWORD で設定してください。");
            }

            return (int)value;
        }

        private static string KindName(RegistryValueKind kind)
        {
            switch (kind)
            {
                case RegistryValueKind.String:
                    return "REG_SZ";
                case RegistryValueKind.ExpandString:
                    return "REG_EXPAND_SZ";
                case RegistryValueKind.DWord:
                    return "REG_DWORD";
                case RegistryValueKind.QWord:
                    return "REG_QWORD";
                case RegistryValueKind.MultiString:
                    return "REG_MULTI_SZ";
                case RegistryValueKind.Binary:
                    return "REG_BINARY";
                default:
                    return kind.ToString();
            }
        }
    }
}
