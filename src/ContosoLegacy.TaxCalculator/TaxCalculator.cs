using System;
using System.Runtime.InteropServices;

[assembly: ComVisible(false)]

namespace ContosoLegacy.TaxCalculator
{
    /// <summary>
    /// 2011 年から社内の複数システムで使っている消費税計算 COM コンポーネントのインターフェイス。
    /// 呼び出し側は ProgID による遅延バインディング (IDispatch) で利用する。
    /// </summary>
    [ComVisible(true)]
    [Guid("AE9F49D5-2C39-4637-9339-E0EF6D5852FA")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface ITaxCalculator
    {
        [DispId(1)]
        string Version { get; }

        [DispId(2)]
        int GetRatePercent(int rateCategory);

        [DispId(3)]
        long CalcTax(long taxableAmount, int rateCategory);
    }

    [ComVisible(true)]
    [Guid("6363C498-7354-41A0-9FC5-F65501E73BBE")]
    [ProgId("ContosoLegacy.TaxCalculator")]
    [ClassInterface(ClassInterfaceType.None)]
    public class TaxCalculator : ITaxCalculator
    {
        public const int StandardRate = 1;
        public const int ReducedRate = 2;

        public string Version
        {
            get { return "ContosoLegacy.TaxCalculator " + typeof(TaxCalculator).Assembly.GetName().Version.ToString(3); }
        }

        public int GetRatePercent(int rateCategory)
        {
            switch (rateCategory)
            {
                case StandardRate:
                    return 10;
                case ReducedRate:
                    return 8;
                default:
                    throw new ArgumentOutOfRangeException("rateCategory", rateCategory, "Unknown tax rate category. Use 1 (standard 10%) or 2 (reduced 8%).");
            }
        }

        /// <summary>
        /// 税率ごとの税抜合計額から消費税額を求める。適格請求書の要件に合わせ、
        /// 端数処理は 1 枚の請求書につき税率ごとに 1 回だけ (切り捨て) 行う。
        /// </summary>
        public long CalcTax(long taxableAmount, int rateCategory)
        {
            if (taxableAmount < 0)
            {
                throw new ArgumentOutOfRangeException("taxableAmount", taxableAmount, "Taxable amount must not be negative.");
            }

            long percent = GetRatePercent(rateCategory);
            return (long)Math.Floor(taxableAmount * percent / 100m);
        }
    }
}
