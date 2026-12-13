using System;
using System.Web.UI;
using ContosoInvoice.Web.Diagnostics;

namespace ContosoInvoice.Web
{
    public partial class DefaultPage : Page
    {
        /// <summary>比較相手の環境 (CONTOSO_COMPARE_URL) のチェック API の URL。未設定なら空。</summary>
        protected string CompareApiUrl { get; private set; }

        protected override void InitializeCulture()
        {
            UiText.ApplyCulture();
            base.InitializeCulture();
        }

        protected void Page_Load(object sender, EventArgs e)
        {
            if (UiText.IsEnglish)
            {
                Title = "Migration dashboard";
            }

            Master.BodyCssClass = "theme-dark";
            Master.ActiveNav = "dashboard";

            var compare = HostingInfo.Current().CompareUrl;
            CompareApiUrl = string.IsNullOrEmpty(compare) ? string.Empty : compare.TrimEnd('/') + "/api/checks.ashx";
        }
    }
}
