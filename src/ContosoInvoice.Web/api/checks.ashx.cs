using System.Web;
using System.Web.Script.Serialization;
using ContosoInvoice.Web.Diagnostics;

namespace ContosoInvoice.Web.Api
{
    /// <summary>
    /// 依存先チェックの結果を JSON で返す。比較用にもう一方の環境のダッシュボードから
    /// ブラウザーで直接取得されるため、読み取り専用の結果に限って CORS を許可している。
    /// </summary>
    public sealed class ChecksHandler : IHttpHandler
    {
        public bool IsReusable
        {
            get { return false; }
        }

        public void ProcessRequest(HttpContext context)
        {
            UiText.ApplyCulture();
            var report = EnvironmentChecks.RunAll();
            var json = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 }.Serialize(report);

            var response = context.Response;
            response.ContentType = "application/json";
            response.Charset = "utf-8";
            response.Cache.SetCacheability(HttpCacheability.NoCache);
            response.Cache.SetNoStore();
            response.AppendHeader("Access-Control-Allow-Origin", "*");
            response.Write(json);
        }
    }
}
