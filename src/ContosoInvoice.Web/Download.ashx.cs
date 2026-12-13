using System.IO;
using System.Web;
using ContosoInvoice.Web.Legacy;

namespace ContosoInvoice.Web
{
    /// <summary>Z: の共有に保存された請求書 PDF を返す。年月とファイル名は書式を検証してから使う。</summary>
    public sealed class DownloadHandler : IHttpHandler
    {
        public bool IsReusable
        {
            get { return true; }
        }

        public void ProcessRequest(HttpContext context)
        {
            UiText.ApplyCulture();
            var month = context.Request.QueryString["m"];
            var file = context.Request.QueryString["f"];
            var path = new InvoiceShare().ResolvePdf(month, file);
            if (path == null)
            {
                context.Response.StatusCode = 400;
                return;
            }

            if (!File.Exists(path))
            {
                context.Response.StatusCode = 404;
                return;
            }

            context.Response.ContentType = "application/pdf";
            context.Response.AppendHeader("Content-Disposition", "inline; filename=" + file);
            context.Response.Cache.SetCacheability(HttpCacheability.Private);
            context.Response.TransmitFile(path);
        }
    }
}
