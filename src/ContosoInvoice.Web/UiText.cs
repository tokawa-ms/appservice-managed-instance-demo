using System;
using System.Configuration;
using System.Globalization;
using System.Threading;

namespace ContosoInvoice.Web
{
    /// <summary>
    /// 画面の表示言語。appSettings の UiLanguage が "en" のときだけ英語で表示する (既定は日本語)。
    /// App Service ではアプリ設定 UiLanguage で上書きできる。
    /// </summary>
    public static class UiText
    {
        public const string SettingName = "UiLanguage";

        private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-US");

        public static bool IsEnglish
        {
            get { return IsEnglishValue(ConfigurationManager.AppSettings[SettingName]); }
        }

        /// <summary>html 要素の lang 属性に入れる値。</summary>
        public static string Lang
        {
            get { return IsEnglish ? "en" : "ja"; }
        }

        /// <summary>frwcli render に渡す帳票テンプレート名。</summary>
        public static string InvoiceTemplate
        {
            get { return IsEnglish ? "invoice-en" : "invoice-jp"; }
        }

        public static string T(string ja, string en)
        {
            return IsEnglish ? en : ja;
        }

        /// <summary>英語表示のときは、.NET の例外メッセージなども英語になるようにスレッドのカルチャを en-US にする。</summary>
        public static void ApplyCulture()
        {
            if (IsEnglish)
            {
                Thread.CurrentThread.CurrentCulture = EnglishCulture;
                Thread.CurrentThread.CurrentUICulture = EnglishCulture;
            }
        }

        internal static bool IsEnglishValue(string value)
        {
            return value != null && string.Equals(value.Trim(), "en", StringComparison.OrdinalIgnoreCase);
        }
    }
}
