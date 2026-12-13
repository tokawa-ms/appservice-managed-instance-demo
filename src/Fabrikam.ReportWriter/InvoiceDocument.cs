using System.Collections.Generic;

namespace Fabrikam.ReportWriter
{
    /// <summary>render コマンドに JSON で渡す請求書データ。</summary>
    public sealed class InvoiceDocument
    {
        public string InvoiceNumber { get; set; }
        public string IssueDate { get; set; }
        public string DueDate { get; set; }
        public string CustomerName { get; set; }
        public string Subject { get; set; }
        public IssuerInfo Issuer { get; set; }
        public List<InvoiceLine> Lines { get; set; }
        public List<TaxSummary> TaxSummaries { get; set; }
        public long TotalAmount { get; set; }
        public string Note { get; set; }
    }

    public sealed class IssuerInfo
    {
        public string Name { get; set; }
        public string RegistrationNumber { get; set; }
        public string Address { get; set; }
        public string Phone { get; set; }
    }

    public sealed class InvoiceLine
    {
        public string Description { get; set; }
        public int Quantity { get; set; }
        public long UnitPrice { get; set; }
        public int TaxRatePercent { get; set; }
        public long Amount { get; set; }
    }

    public sealed class TaxSummary
    {
        public int RatePercent { get; set; }
        public long TaxableAmount { get; set; }
        public long Tax { get; set; }
    }
}
