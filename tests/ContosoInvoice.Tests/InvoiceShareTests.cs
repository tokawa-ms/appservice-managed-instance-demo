using System;
using System.IO;
using ContosoInvoice.Web.Legacy;
using Xunit;

namespace ContosoInvoice.Tests
{
    public class InvoiceShareTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "contoso-share-" + Guid.NewGuid().ToString("N"), "Invoices");

        public void Dispose()
        {
            var parent = Path.GetDirectoryName(_root);
            if (Directory.Exists(parent))
            {
                Directory.Delete(parent, true);
            }
        }

        [Theory]
        [InlineData("2026-01", true)]
        [InlineData("2026-1", false)]
        [InlineData("..", false)]
        [InlineData("2026-01\\..", false)]
        [InlineData(null, false)]
        public void IsValidMonth(string month, bool expected)
        {
            Assert.Equal(expected, InvoiceShare.IsValidMonth(month));
        }

        [Theory]
        [InlineData("INV-260109-153012AB.pdf", true)]
        [InlineData("INV-260109-153012ab.pdf", false)]
        [InlineData("..\\INV-260109-153012AB.pdf", false)]
        [InlineData("INV-260109-153012AB.json", false)]
        [InlineData(null, false)]
        public void IsValidPdfFileName(string fileName, bool expected)
        {
            Assert.Equal(expected, InvoiceShare.IsValidPdfFileName(fileName));
        }

        [Fact]
        public void NewInvoiceNumber_produces_a_name_the_download_handler_accepts()
        {
            var number = InvoiceService.NewInvoiceNumber(new DateTime(2026, 1, 9, 15, 30, 12));

            Assert.Matches(@"^INV-260109-153012[0-9A-Z]{2}$", number);
            Assert.True(InvoiceShare.IsValidPdfFileName(number + ".pdf"));
        }

        [Fact]
        public void ResolvePdf_rejects_path_traversal()
        {
            var share = new InvoiceShare(_root);

            Assert.Null(share.ResolvePdf("..", "INV-260109-153012AB.pdf"));
            Assert.Null(share.ResolvePdf("2026-01", "..\\..\\web.config"));
            Assert.Equal(Path.Combine(_root, "2026-01", "INV-260109-153012AB.pdf"), share.ResolvePdf("2026-01", "INV-260109-153012AB.pdf"));
        }

        [Fact]
        public void Save_writes_pdf_and_record_that_ListRecent_reads_back()
        {
            var share = new InvoiceShare(_root);
            var source = Path.GetTempFileName();
            File.WriteAllText(source, "%PDF-1.4 test");

            try
            {
                share.Save(source, Record("INV-260109-153012AB", "2026-01", "2026-01-09 15:30:12"));
                share.Save(source, Record("INV-260210-090000CD", "2026-02", "2026-02-10 09:00:00"));

                var recent = share.ListRecent(10);

                Assert.Equal(2, share.CountInvoices());
                Assert.Equal(new[] { "INV-260210-090000CD", "INV-260109-153012AB" }, new[] { recent[0].InvoiceNumber, recent[1].InvoiceNumber });
                Assert.Equal("株式会社テスト", recent[0].CustomerName);
                Assert.True(File.Exists(share.ResolvePdf("2026-01", "INV-260109-153012AB.pdf")));
            }
            finally
            {
                File.Delete(source);
            }
        }

        [Fact]
        public void ListRecent_returns_empty_when_share_is_missing()
        {
            Assert.Empty(new InvoiceShare(_root).ListRecent(10));
        }

        private static InvoiceRecord Record(string number, string month, string issuedAt)
        {
            return new InvoiceRecord
            {
                InvoiceNumber = number,
                Month = month,
                PdfFileName = number + ".pdf",
                CustomerName = "株式会社テスト",
                Subject = "テスト",
                TotalAmount = 1100,
                IssuedAt = issuedAt,
            };
        }
    }
}
