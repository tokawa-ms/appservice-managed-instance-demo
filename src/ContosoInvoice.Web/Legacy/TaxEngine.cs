using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ContosoInvoice.Web.Legacy
{
    public sealed class ComRegistration
    {
        public string ProgId { get; set; }
        public string Clsid { get; set; }
        public string InprocServer { get; set; }
        public string CodeBase { get; set; }
        public string Assembly { get; set; }
        public string ThreadingModel { get; set; }
    }

    /// <summary>
    /// 社内共通部品 ContosoLegacy.TaxCalculator (COM) を ProgID で遅延バインディングして呼び出す。
    /// 移行前の VBScript / ASP 時代から変わっていない呼び出し方。
    /// </summary>
    public sealed class TaxEngine : IDisposable
    {
        public const string ProgId = "ContosoLegacy.TaxCalculator";
        public const int StandardRate = 1;
        public const int ReducedRate = 2;

        private object _instance;

        public TaxEngine()
        {
            // throwOnError: true で、未登録時は OS からの COMException (CO_E_CLASSSTRING など) をそのまま返す
            var type = Type.GetTypeFromProgID(ProgId, true);
            _instance = Activator.CreateInstance(type);
        }

        public string Version
        {
            get { return Convert.ToString(Invoke("Version", BindingFlags.GetProperty)); }
        }

        public int GetRatePercent(int rateCategory)
        {
            return Convert.ToInt32(Invoke("GetRatePercent", BindingFlags.InvokeMethod, rateCategory));
        }

        public long CalcTax(long taxableAmount, int rateCategory)
        {
            return Convert.ToInt64(Invoke("CalcTax", BindingFlags.InvokeMethod, taxableAmount, rateCategory));
        }

        public void Dispose()
        {
            if (_instance != null && Marshal.IsComObject(_instance))
            {
                Marshal.FinalReleaseComObject(_instance);
            }

            _instance = null;
        }

        /// <summary>HKCR 上の登録情報を読み取る。未登録なら null。</summary>
        public static ComRegistration DescribeRegistration()
        {
            using (var hkcr = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry64))
            using (var progIdKey = hkcr.OpenSubKey(ProgId + @"\CLSID"))
            {
                if (progIdKey == null)
                {
                    return null;
                }

                var clsid = progIdKey.GetValue(null) as string;
                var registration = new ComRegistration { ProgId = ProgId, Clsid = clsid };
                using (var inproc = hkcr.OpenSubKey(@"CLSID\" + clsid + @"\InprocServer32"))
                {
                    if (inproc != null)
                    {
                        registration.InprocServer = inproc.GetValue(null) as string;
                        registration.CodeBase = inproc.GetValue("CodeBase") as string;
                        registration.Assembly = inproc.GetValue("Assembly") as string;
                        registration.ThreadingModel = inproc.GetValue("ThreadingModel") as string;
                    }
                }

                return registration;
            }
        }

        private object Invoke(string name, BindingFlags flags, params object[] args)
        {
            if (_instance == null)
            {
                throw new ObjectDisposedException("TaxEngine");
            }

            // RCW (__ComObject) なら IDispatch 経由、同一ドメインで直接生成された場合はリフレクションで呼ばれる
            return _instance.GetType().InvokeMember(name, flags, null, _instance, args);
        }
    }
}
