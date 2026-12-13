using System;
using System.Collections.Generic;

namespace ContosoInvoice.Web.Diagnostics
{
    public sealed class CheckFact
    {
        public CheckFact()
        {
        }

        public CheckFact(string label, string value, bool mono = false)
        {
            Label = label;
            Value = value;
            Mono = mono;
        }

        public string Label { get; set; }
        public string Value { get; set; }
        public bool Mono { get; set; }
    }

    public sealed class CheckItem
    {
        public string Title { get; set; }
        public string Subtitle { get; set; }
        public string Meta { get; set; }
        public string Badge { get; set; }
    }

    public sealed class CheckGauge
    {
        public string Label { get; set; }
        public double Ratio { get; set; }
        public string Text { get; set; }
    }

    public sealed class CheckError
    {
        public string Type { get; set; }
        public string Message { get; set; }
        public string HResult { get; set; }

        public static CheckError From(Exception ex)
        {
            return new CheckError
            {
                Type = ex.GetType().FullName,
                Message = (ex.Message ?? string.Empty).Trim(),
                HResult = "0x" + ex.HResult.ToString("X8"),
            };
        }
    }

    public sealed class CheckResult
    {
        public CheckResult()
        {
            Facts = new List<CheckFact>();
            Items = new List<CheckItem>();
        }

        public string Id { get; set; }
        public int Order { get; set; }

        /// <summary>オンプレミスでの前提 (移行の障壁)。</summary>
        public string Legacy { get; set; }
        public string LegacyDetail { get; set; }

        /// <summary>障壁を解消するプラットフォームの機能。</summary>
        public string Feature { get; set; }
        public string FeatureDetail { get; set; }

        /// <summary>ok / warn / ng</summary>
        public string Status { get; set; }
        public string Summary { get; set; }
        public long ElapsedMs { get; set; }

        public List<CheckFact> Facts { get; private set; }
        public string ItemsTitle { get; set; }
        public List<CheckItem> Items { get; private set; }
        public CheckGauge Gauge { get; set; }
        public string ConsoleTitle { get; set; }
        public string Console { get; set; }
        public CheckError Error { get; set; }

        internal string OkSummary { get; set; }
        internal string FailSummary { get; set; }
    }

    public sealed class CheckReport
    {
        public string GeneratedAt { get; set; }
        public HostingInfo Hosting { get; set; }
        public List<CheckResult> Checks { get; set; }
        public int OkCount { get; set; }
        public int Total { get; set; }
    }
}
