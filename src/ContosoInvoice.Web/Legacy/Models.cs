using System;
using System.Collections.Generic;

namespace ContosoInvoice.Web.Legacy
{
    /// <summary>オンプレミス前提の依存先 (レジストリ、ドライブ、COM など) が見つからないときの例外。</summary>
    [Serializable]
    public sealed class LegacyDependencyException : Exception
    {
        public LegacyDependencyException(string message)
            : base(message)
        {
        }

        public LegacyDependencyException(string message, Exception inner)
            : base(message, inner)
        {
        }
    }

    /// <summary>HKLM\SOFTWARE\Contoso\InvoiceSystem に保存されている発行元情報。</summary>
    public sealed class IssuerSettings
    {
        public string Name { get; set; }
        public string RegistrationNumber { get; set; }
        public string Address { get; set; }
        public string Phone { get; set; }
        public string BankAccount { get; set; }
        public string DbConnectionString { get; set; }
        public int MaxLinesPerInvoice { get; set; }
    }

    public sealed class InvoiceLineInput
    {
        public string Description { get; set; }
        public int Quantity { get; set; }
        public long UnitPrice { get; set; }

        /// <summary>1 = 標準税率 (10%)、2 = 軽減税率 (8%)。COM コンポーネントの区分値と同じ。</summary>
        public int TaxCategory { get; set; }

        public long Amount
        {
            get { return Quantity * UnitPrice; }
        }
    }

    public sealed class InvoiceRequest
    {
        public InvoiceRequest()
        {
            Lines = new List<InvoiceLineInput>();
        }

        public string CustomerName { get; set; }
        public string Subject { get; set; }
        public DateTime DueDate { get; set; }
        public string Note { get; set; }
        public List<InvoiceLineInput> Lines { get; private set; }
    }

    /// <summary>Z: の共有に PDF と並べて保存する発行記録 (JSON)。</summary>
    public sealed class InvoiceRecord
    {
        public string InvoiceNumber { get; set; }
        public string Month { get; set; }
        public string PdfFileName { get; set; }
        public string CustomerName { get; set; }
        public string Subject { get; set; }
        public long TotalAmount { get; set; }
        public string IssuedAt { get; set; }
        public string IssuedBy { get; set; }
        public string InstanceId { get; set; }
    }

    public enum StepStatus
    {
        Pending,
        Succeeded,
        Failed,
        Skipped,
    }

    public sealed class PipelineStep
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Target { get; set; }
        public string Mechanism { get; set; }
        public StepStatus Status { get; set; }
        public string Message { get; set; }
        public string ErrorType { get; set; }
        public long ElapsedMs { get; set; }
    }

    public sealed class IssueResult
    {
        public IssueResult()
        {
            Steps = new List<PipelineStep>();
        }

        public List<PipelineStep> Steps { get; private set; }
        public InvoiceRecord Record { get; set; }

        public bool Succeeded
        {
            get { return Record != null; }
        }
    }

    /// <summary>frwcli render に渡す JSON。Fabrikam ReportWriter の入力仕様に合わせている。</summary>
    public sealed class ReportDocument
    {
        public string InvoiceNumber { get; set; }
        public string IssueDate { get; set; }
        public string DueDate { get; set; }
        public string CustomerName { get; set; }
        public string Subject { get; set; }
        public ReportIssuer Issuer { get; set; }
        public List<ReportLine> Lines { get; set; }
        public List<ReportTaxSummary> TaxSummaries { get; set; }
        public long TotalAmount { get; set; }
        public string Note { get; set; }
    }

    public sealed class ReportIssuer
    {
        public string Name { get; set; }
        public string RegistrationNumber { get; set; }
        public string Address { get; set; }
        public string Phone { get; set; }
    }

    public sealed class ReportLine
    {
        public string Description { get; set; }
        public int Quantity { get; set; }
        public long UnitPrice { get; set; }
        public int TaxRatePercent { get; set; }
        public long Amount { get; set; }
    }

    public sealed class ReportTaxSummary
    {
        public int RatePercent { get; set; }
        public long TaxableAmount { get; set; }
        public long Tax { get; set; }
    }
}
