using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fabrikam.ReportWriter.Pdf;

namespace Fabrikam.ReportWriter
{
    internal sealed class RenderContext
    {
        public string HostName { get; set; }
        public string MaskedLicense { get; set; }
        public DateTimeOffset GeneratedAt { get; set; }
        public string Template { get; set; } = InvoiceRenderer.TemplateJapanese;
    }

    /// <summary>テンプレート invoice-jp (A4 縦 1 ページの適格請求書) と、同じレイアウトの英語版 invoice-en。</summary>
    internal sealed class InvoiceRenderer
    {
        internal const int MaxLines = 10;
        internal const string TemplateJapanese = "invoice-jp";
        internal const string TemplateEnglish = "invoice-en";

        private const double PageWidth = 595.28;
        private const double PageHeight = 841.89;
        private const double Left = 48;
        private const double Right = 547.28;
        private const double MetaX = 372;
        private const double IssuerTextWidth = 128;

        private static readonly double[] Columns = { Left, 74, 302, 350, 424, 504, Right };
        private static readonly CultureInfo Ja = CultureInfo.GetCultureInfo("ja-JP");
        private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

        private readonly RenderContext _context;
        private readonly bool _en;

        public InvoiceRenderer(RenderContext context)
        {
            _context = context;
            _en = string.Equals(context.Template, TemplateEnglish, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsKnownTemplate(string template)
        {
            return string.Equals(template, TemplateJapanese, StringComparison.OrdinalIgnoreCase)
                || string.Equals(template, TemplateEnglish, StringComparison.OrdinalIgnoreCase);
        }

        private string TemplateName
        {
            get { return _en ? TemplateEnglish : TemplateJapanese; }
        }

        private string L(string ja, string en)
        {
            return _en ? en : ja;
        }

        public byte[] Render(InvoiceDocument doc)
        {
            var canvas = new PdfCanvas();
            DrawHeader(canvas, doc);
            DrawCustomer(canvas, doc);
            DrawIssuer(canvas, doc);
            var tableBottom = DrawLines(canvas, doc);
            DrawTaxSummary(canvas, doc, tableBottom - 10);
            DrawNote(canvas, doc, tableBottom - 10);
            DrawFooter(canvas);
            return BuildPdf(canvas, doc);
        }

        private static void Accent(PdfCanvas c)
        {
            c.FillColor(0.07, 0.29, 0.43);
        }

        private static void Ink(PdfCanvas c)
        {
            c.FillColor(0.12, 0.12, 0.14);
        }

        private static void Muted(PdfCanvas c)
        {
            c.FillColor(0.42, 0.44, 0.48);
        }

        private void DrawHeader(PdfCanvas c, InvoiceDocument doc)
        {
            Accent(c);
            c.FillRect(0, PageHeight - 10, PageWidth, 10);

            Ink(c);
            c.Text(PageWidth / 2, PageHeight - 62, 24, L("請　求　書", "INVOICE"), TextAlign.Center, bold: true);
            c.StrokeColor(0.12, 0.12, 0.14);
            c.LineWidth(1.2);
            c.Line((PageWidth / 2) - 78, PageHeight - 70, (PageWidth / 2) + 78, PageHeight - 70);
            c.LineWidth(0.4);
            c.Line((PageWidth / 2) - 78, PageHeight - 73, (PageWidth / 2) + 78, PageHeight - 73);

            var rows = new[]
            {
                Tuple.Create(L("請求書番号", "Invoice No."), doc.InvoiceNumber),
                Tuple.Create(L("発行日", "Issue date"), FormatDate(doc.IssueDate)),
                Tuple.Create(L("お支払期限", "Due date"), FormatDate(doc.DueDate)),
            };

            var y = 742.0;
            c.StrokeColor(0.75, 0.77, 0.8);
            c.LineWidth(0.3);
            foreach (var row in rows)
            {
                Muted(c);
                c.Text(MetaX, y, 8.5, row.Item1);
                Ink(c);
                c.Text(Right, y, 9.5, row.Item2, TextAlign.Right);
                c.Line(MetaX, y - 4, Right, y - 4);
                y -= 15;
            }

            const double narrow = 0.5;
            const double wide = 1.25;
            const double barHeight = 22;
            var barcodeWidth = Code39.Width(doc.InvoiceNumber, narrow, wide);
            var barX = Right - barcodeWidth;
            var barY = 676.0;
            Ink(c);
            foreach (var bar in Code39.Bars(doc.InvoiceNumber, narrow, wide))
            {
                c.FillRect(barX + bar.Item1, barY, bar.Item2, barHeight);
            }

            Muted(c);
            c.Text(barX + (barcodeWidth / 2), barY - 8, 6.5, "*" + doc.InvoiceNumber + "*", TextAlign.Center);
        }

        private void DrawCustomer(PdfCanvas c, InvoiceDocument doc)
        {
            if (_en)
            {
                Muted(c);
                c.Text(Left, 742, 8.5, "Bill to");
            }

            Ink(c);
            var name = Ellipsize(doc.CustomerName ?? string.Empty, 15, 250);
            c.Text(Left, 728, 15, name, TextAlign.Left, bold: true);
            if (!_en)
            {
                c.Text(Left + PdfCanvas.Measure(name, 15) + 6, 728, 11, "御中");
            }

            c.StrokeColor(0.12, 0.12, 0.14);
            c.LineWidth(0.8);
            c.Line(Left, 721, 330, 721);

            c.Text(Left, 702, 9.5, L("件名：", "Subject: ") + Ellipsize(doc.Subject ?? string.Empty, 9.5, 250));
            Muted(c);
            c.Text(Left, 686, 9, L("下記のとおりご請求申し上げます。", "We hereby invoice you as follows."));

            Accent(c);
            c.FillRect(Left, 640, 100, 34);
            c.FillColor(1, 1, 1);
            c.Text(Left + 50, 653.5, 9.5, L("ご請求金額 (税込)", "Total (incl. tax)"), TextAlign.Center, bold: true);
            c.StrokeColor(0.07, 0.29, 0.43);
            c.LineWidth(1);
            c.StrokeRect(Left, 640, 282, 34);
            Ink(c);
            c.Text(Left + 272, 650, 18, _en ? Money(doc.TotalAmount) : "￥" + doc.TotalAmount.ToString("N0", Ja) + " -", TextAlign.Right, bold: true);
        }

        private void DrawIssuer(PdfCanvas c, InvoiceDocument doc)
        {
            var issuer = doc.Issuer ?? new IssuerInfo();
            var y = 652.0;
            Ink(c);
            var nameSize = _en ? FitSize(issuer.Name, 11, 9, IssuerTextWidth) : 11;
            foreach (var line in WrapText(issuer.Name, nameSize, IssuerTextWidth).Take(2))
            {
                c.Text(MetaX, y, nameSize, line, TextAlign.Left, bold: true);
                y -= 14;
            }

            Muted(c);
            c.Text(MetaX, y, 7.5, L("登録番号 ", "Registration No. ") + (issuer.RegistrationNumber ?? string.Empty));
            y -= 11;
            foreach (var line in WrapText(issuer.Address, 7.5, IssuerTextWidth).Take(2))
            {
                c.Text(MetaX, y, 7.5, line);
                y -= 11;
            }

            if (!string.IsNullOrEmpty(issuer.Phone))
            {
                c.Text(MetaX, y, 7.5, L("TEL ", "Tel: ") + issuer.Phone);
            }

            // 日付印 (データ印)
            const double cx = Right - 24;
            const double cy = 632;
            const double r = 21;
            const double chord = 6.5;
            var half = Math.Sqrt((r * r) - (chord * chord));
            c.StrokeColor(0.84, 0.11, 0.13);
            c.LineWidth(1.1);
            c.StrokeCircle(cx, cy, r);
            c.LineWidth(0.7);
            c.Line(cx - half, cy + chord, cx + half, cy + chord);
            c.Line(cx - half, cy - chord, cx + half, cy - chord);
            c.FillColor(0.84, 0.11, 0.13);
            if (_en)
            {
                c.Text(cx, cy + 9.5, 5.5, "ACCOUNTS", TextAlign.Center, bold: true);
                c.Text(cx, cy - 2.4, 6.8, SealDate(doc.IssueDate), TextAlign.Center);
                c.Text(cx, cy - 15.5, 5.5, "APPROVED", TextAlign.Center, bold: true);
                return;
            }

            c.Text(cx, cy + 9.5, 6.5, "経理部", TextAlign.Center, bold: true);
            c.Text(cx, cy - 2.4, 6.8, SealDate(doc.IssueDate), TextAlign.Center);
            c.Text(cx, cy - 15.5, 7, "承認", TextAlign.Center, bold: true);
        }

        private double DrawLines(PdfCanvas c, InvoiceDocument doc)
        {
            const double top = 600;
            const double headerHeight = 18;
            const double rowHeight = 21;
            var rowCount = Math.Max(doc.Lines.Count, 8);
            var bottom = top - headerHeight - (rowCount * rowHeight);
            var width = Right - Left;

            c.FillColor(0.92, 0.93, 0.95);
            c.FillRect(Left, top - headerHeight, width, headerHeight);
            for (var i = 0; i < rowCount; i++)
            {
                if (i % 2 == 1)
                {
                    c.FillColor(0.975, 0.98, 0.985);
                    c.FillRect(Left, top - headerHeight - ((i + 1) * rowHeight), width, rowHeight);
                }
            }

            Ink(c);
            var headers = _en
                ? new[] { "No.", "Description", "Qty", "Unit price", "Net amount", "Tax rate" }
                : new[] { "No", "品目・内容", "数量", "単価", "金額 (税抜)", "税率" };
            for (var i = 0; i < headers.Length; i++)
            {
                var center = (Columns[i] + Columns[i + 1]) / 2;
                c.Text(center, top - 12.5, 8.5, headers[i], TextAlign.Center, bold: true);
            }

            for (var i = 0; i < doc.Lines.Count; i++)
            {
                var line = doc.Lines[i];
                var baseline = top - headerHeight - (i * rowHeight) - 14;
                var reduced = line.TaxRatePercent == 8;
                c.Text((Columns[0] + Columns[1]) / 2, baseline, 9, (i + 1).ToString(CultureInfo.InvariantCulture), TextAlign.Center);
                c.Text(Columns[1] + 6, baseline, 9, Ellipsize((line.Description ?? string.Empty) + (reduced ? L(" ※", " *") : string.Empty), 9, Columns[2] - Columns[1] - 12));
                c.Text(Columns[3] - 6, baseline, 9, line.Quantity.ToString("N0", Ja), TextAlign.Right);
                c.Text(Columns[4] - 6, baseline, 9, line.UnitPrice.ToString("N0", Ja), TextAlign.Right);
                c.Text(Columns[5] - 6, baseline, 9, line.Amount.ToString("N0", Ja), TextAlign.Right);
                c.Text((Columns[5] + Columns[6]) / 2, baseline, 9, line.TaxRatePercent.ToString(CultureInfo.InvariantCulture) + "%", TextAlign.Center);
            }

            c.StrokeColor(0.78, 0.8, 0.83);
            c.LineWidth(0.3);
            for (var i = 1; i < rowCount; i++)
            {
                var y = top - headerHeight - (i * rowHeight);
                c.Line(Left, y, Right, y);
            }

            for (var i = 1; i < Columns.Length - 1; i++)
            {
                c.Line(Columns[i], top, Columns[i], bottom);
            }

            c.StrokeColor(0.25, 0.27, 0.3);
            c.LineWidth(0.8);
            c.StrokeRect(Left, bottom, width, top - bottom);
            c.Line(Left, top - headerHeight, Right, top - headerHeight);
            return bottom;
        }

        private void DrawTaxSummary(PdfCanvas c, InvoiceDocument doc, double top)
        {
            const double x = 330;
            const double rowHeight = 16;
            var rows = new List<Tuple<string, long>>();
            foreach (var summary in (doc.TaxSummaries ?? new List<TaxSummary>()).OrderByDescending(s => s.RatePercent))
            {
                if (_en)
                {
                    rows.Add(Tuple.Create("Subtotal at " + summary.RatePercent + "% (excl. tax)", summary.TaxableAmount));
                    rows.Add(Tuple.Create("Consumption tax (" + summary.RatePercent + "%)", summary.Tax));
                    continue;
                }

                rows.Add(Tuple.Create(summary.RatePercent + "% 対象 (税抜)", summary.TaxableAmount));
                rows.Add(Tuple.Create("消費税 (" + summary.RatePercent + "%)", summary.Tax));
            }

            var y = top;
            c.StrokeColor(0.78, 0.8, 0.83);
            c.LineWidth(0.3);
            foreach (var row in rows)
            {
                Muted(c);
                c.Text(x + 8, y - 11.5, 8.5, row.Item1);
                Ink(c);
                c.Text(Right - 6, y - 11.5, 9, _en ? Money(row.Item2) : "￥" + row.Item2.ToString("N0", Ja), TextAlign.Right);
                c.Line(x, y - rowHeight, Right, y - rowHeight);
                y -= rowHeight;
            }

            c.FillColor(0.9, 0.94, 0.97);
            c.FillRect(x, y - 20, Right - x, 20);
            c.StrokeColor(0.07, 0.29, 0.43);
            c.LineWidth(0.8);
            c.Line(x, y, Right, y);
            c.Line(x, y - 20, Right, y - 20);
            Ink(c);
            c.Text(x + 8, y - 14, 9.5, L("合計 (税込)", "Total (incl. tax)"), TextAlign.Left, bold: true);
            c.Text(Right - 6, y - 14.5, 11, _en ? Money(doc.TotalAmount) : "￥" + doc.TotalAmount.ToString("N0", Ja), TextAlign.Right, bold: true);
        }

        private void DrawNote(PdfCanvas c, InvoiceDocument doc, double top)
        {
            const double width = 266;
            const double height = 92;
            c.FillColor(0.92, 0.93, 0.95);
            c.FillRect(Left, top - 15, width, 15);
            c.StrokeColor(0.25, 0.27, 0.3);
            c.LineWidth(0.6);
            c.StrokeRect(Left, top - height, width, height);
            Ink(c);
            c.Text(Left + 8, top - 10.5, 8, L("備考", "Notes"), TextAlign.Left, bold: true);

            var text = doc.Note ?? string.Empty;
            if (doc.Lines.Any(l => l.TaxRatePercent == 8))
            {
                text = L("※ は軽減税率 (8%) の対象品目です。\n", "* Items marked * are subject to the reduced tax rate (8%).\n") + text;
            }

            var y = top - 28.0;
            foreach (var line in WrapText(text, 8, width - 16).Take(6))
            {
                c.Text(Left + 8, y, 8, line);
                y -= 11.5;
            }
        }

        private void DrawFooter(PdfCanvas c)
        {
            c.StrokeColor(0.75, 0.77, 0.8);
            c.LineWidth(0.3);
            c.Line(Left, 58, Right, 58);
            Muted(c);
            var footer = string.Format(
                CultureInfo.InvariantCulture,
                "Generated by {0} {1} / template: {2} / host: {3} / license: {4} / {5:yyyy-MM-dd HH:mm:ss zzz}",
                Program.ProductName,
                Program.ProductVersion,
                TemplateName,
                _context.HostName,
                _context.MaskedLicense,
                _context.GeneratedAt);
            c.Text(Left, 46, 6.5, footer);
        }

        private byte[] BuildPdf(PdfCanvas canvas, InvoiceDocument doc)
        {
            var pdf = new PdfBuilder();
            var catalog = pdf.Reserve();
            var pages = pdf.Reserve();
            var page = pdf.Reserve();
            var content = pdf.Reserve();
            var font = pdf.Reserve();
            var cidFont = pdf.Reserve();
            var descriptor = pdf.Reserve();
            var info = pdf.Reserve();

            pdf.Set(catalog, "<< /Type /Catalog /Pages " + pages + " 0 R >>");
            pdf.Set(pages, "<< /Type /Pages /Kids [" + page + " 0 R] /Count 1 >>");
            pdf.Set(page, "<< /Type /Page /Parent " + pages + " 0 R /MediaBox [0 0 595.28 841.89] /Resources << /Font << /F1 " + font + " 0 R >> /ProcSet [/PDF /Text] >> /Contents " + content + " 0 R >>");
            pdf.SetStream(content, canvas.ToBytes());
            pdf.Set(font, "<< /Type /Font /Subtype /Type0 /BaseFont /HeiseiKakuGo-W5-UniJIS-UCS2-HW-H /Encoding /UniJIS-UCS2-HW-H /DescendantFonts [" + cidFont + " 0 R] >>");
            pdf.Set(cidFont, "<< /Type /Font /Subtype /CIDFontType0 /BaseFont /HeiseiKakuGo-W5 /CIDSystemInfo << /Registry (Adobe) /Ordering (Japan1) /Supplement 2 >> /FontDescriptor " + descriptor + " 0 R /DW 1000 /W [231 389 500] >>");
            pdf.Set(descriptor, "<< /Type /FontDescriptor /FontName /HeiseiKakuGo-W5 /Flags 4 /FontBBox [-92 -250 1010 922] /ItalicAngle 0 /Ascent 752 /Descent -221 /CapHeight 737 /StemV 114 /Style << /Panose <0801020b0600000000000000> >> >>");
            pdf.Set(info, "<< /Title " + PdfBuilder.TextString(L("請求書 ", "Invoice ") + doc.InvoiceNumber)
                + " /Author " + PdfBuilder.TextString(doc.Issuer == null ? string.Empty : doc.Issuer.Name)
                + " /Producer (" + Program.ProductName + " " + Program.ProductVersion + ")"
                + " /Creator (frwcli render --template " + TemplateName + ")"
                + " /CreationDate (" + PdfDate(_context.GeneratedAt) + ") >>");
            return pdf.Build(catalog, info);
        }

        private static string Ellipsize(string text, double size, double maxWidth)
        {
            if (PdfCanvas.Measure(text, size) <= maxWidth)
            {
                return text;
            }

            var result = text;
            while (result.Length > 0 && PdfCanvas.Measure(result + "…", size) > maxWidth)
            {
                result = result.Substring(0, result.Length - 1);
            }

            return result + "…";
        }

        private string FormatDate(string isoDate)
        {
            DateTime date;
            if (!DateTime.TryParseExact(isoDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            {
                return isoDate ?? string.Empty;
            }

            return _en ? date.ToString("MMMM d, yyyy", En) : date.ToString("yyyy年M月d日", Ja);
        }

        private static string Money(long amount)
        {
            return "JPY " + amount.ToString("N0", En);
        }

        /// <summary>英語は単語単位、日本語は従来どおり文字単位で折り返す。</summary>
        private IList<string> WrapText(string text, double size, double maxWidth)
        {
            return _en ? WrapWords(text, size, maxWidth) : PdfCanvas.Wrap(text, size, maxWidth);
        }

        internal static IList<string> WrapWords(string text, double size, double maxWidth)
        {
            var lines = new List<string>();
            foreach (var paragraph in (text ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
            {
                var current = string.Empty;
                foreach (var word in paragraph.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var candidate = current.Length == 0 ? word : current + " " + word;
                    if (PdfCanvas.Measure(candidate, size) <= maxWidth)
                    {
                        current = candidate;
                        continue;
                    }

                    if (current.Length > 0)
                    {
                        lines.Add(current);
                    }

                    // 1 語だけで幅を超える場合は文字単位で分割する
                    var pieces = PdfCanvas.Wrap(word, size, maxWidth);
                    for (var i = 0; i < pieces.Count - 1; i++)
                    {
                        lines.Add(pieces[i]);
                    }

                    current = pieces[pieces.Count - 1];
                }

                lines.Add(current);
            }

            return lines;
        }

        private static double FitSize(string text, double size, double minSize, double maxWidth)
        {
            while (size > minSize && PdfCanvas.Measure(text ?? string.Empty, size) > maxWidth)
            {
                size -= 0.5;
            }

            return size;
        }

        private static string SealDate(string isoDate)
        {
            DateTime date;
            return DateTime.TryParseExact(isoDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
                ? date.ToString("yy.MM.dd", CultureInfo.InvariantCulture)
                : string.Empty;
        }

        private static string PdfDate(DateTimeOffset value)
        {
            var offset = value.Offset;
            var sign = offset < TimeSpan.Zero ? "-" : "+";
            return "D:" + value.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + sign
                + Math.Abs(offset.Hours).ToString("00", CultureInfo.InvariantCulture) + "'"
                + Math.Abs(offset.Minutes).ToString("00", CultureInfo.InvariantCulture) + "'";
        }
    }
}
