using System;
using System.Web.UI;
using ContosoInvoice.Web.Diagnostics;

namespace ContosoInvoice.Web
{
    public partial class SiteMaster : MasterPage
    {
        public SiteMaster()
        {
            BodyCssClass = "theme-light";
        }

        public string BodyCssClass { get; set; }

        public string ActiveNav { get; set; }

        protected HostingInfo Hosting { get; private set; }

        protected void Page_Init(object sender, EventArgs e)
        {
            Hosting = HostingInfo.Current();
        }

        protected override void OnPreRender(EventArgs e)
        {
            PageBody.Attributes["class"] = BodyCssClass;
            base.OnPreRender(e);
        }

        protected string NavClass(string id)
        {
            return string.Equals(id, ActiveNav, StringComparison.Ordinal) ? "active" : string.Empty;
        }
    }
}
