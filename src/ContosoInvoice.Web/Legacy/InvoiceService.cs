using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace ContosoInvoice.Web.Legacy
{
    /// <summary>
    /// 請求書発行の業務処理。オンプレミス時代のコードから処理順と依存先を変えていない。
    /// 途中の手順が失敗した時点で処理を止め、以降の手順は実行しない。
    /// </summary>
    public sealed class InvoiceService
    {
        private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

        private readonly InvoiceShare _share;
        private readonly InvoiceEventQueue _queue;

        public InvoiceService()
            : this(new InvoiceShare(), new InvoiceEventQueue())
        {
        }

        public InvoiceService(InvoiceShare share, InvoiceEventQueue queue)
        {
            _share = share;
            _queue = queue;
        }

        public static IList<PipelineStep> PlannedSteps(InvoiceShare share, InvoiceEventQueue queue)
        {
            if (UiText.IsEnglish)
            {
                return new List<PipelineStep>
                {
                    new PipelineStep { Id = "registry", Title = "Read issuer details from the registry", Target = LegacySettings.DisplayPath, Mechanism = "Registry adapter + Key Vault" },
                    new PipelineStep { Id = "com", Title = "Calculate consumption tax with the COM component", Target = TaxEngine.ProgId, Mechanism = "Configuration script (COM registration with regasm)" },
                    new PipelineStep { Id = "tool", Title = "Create the PDF with the third-party tool", Target = "frwcli.exe (" + ReportWriterCli.ProductName + ")", Mechanism = "Configuration script (silent MSI install)" },
                    new PipelineStep { Id = "drive", Title = "Save to the " + share.DriveRoot.TrimEnd('\\') + " drive", Target = share.Root, Mechanism = "Storage mount" },
                    new PipelineStep { Id = "msmq", Title = "Notify the core system via MSMQ", Target = queue.Path, Mechanism = "Configuration script (MSMQ Windows feature)" },
                };
            }

            return new List<PipelineStep>
            {
                new PipelineStep { Id = "registry", Title = "発行元情報をレジストリから読み込む", Target = LegacySettings.DisplayPath, Mechanism = "レジストリ アダプター + Key Vault" },
                new PipelineStep { Id = "com", Title = "消費税を COM コンポーネントで計算する", Target = TaxEngine.ProgId, Mechanism = "構成スクリプト (regasm で COM 登録)" },
                new PipelineStep { Id = "tool", Title = "他社製ツールで PDF を作成する", Target = "frwcli.exe (" + ReportWriterCli.ProductName + ")", Mechanism = "構成スクリプト (MSI をサイレント インストール)" },
                new PipelineStep { Id = "drive", Title = share.DriveRoot + " ドライブに保存する", Target = share.Root, Mechanism = "ストレージ マウント" },
                new PipelineStep { Id = "msmq", Title = "MSMQ で基幹システムへ通知する", Target = queue.Path, Mechanism = "構成スクリプト (Windows 機能 MSMQ)" },
            };
        }

        public IssueResult Issue(InvoiceRequest request)
        {
            var result = new IssueResult();
            result.Steps.AddRange(PlannedSteps(_share, _queue));

            var now = DateTime.Now;
            var invoiceNumber = NewInvoiceNumber(now);
            IssuerSettings issuer = null;
            ReportDocument document = null;
            string tempPdf = null;
            InvoiceRecord record = null;

            try
            {
                if (!Run(result, "registry", () =>
                {
                    issuer = LegacySettings.Load();
                    if (request.Lines.Count > issuer.MaxLinesPerInvoice)
                    {
                        throw new InvalidOperationException(UiText.IsEnglish
                            ? "An invoice can have up to " + issuer.MaxLinesPerInvoice + " line items (MaxLinesPerInvoice)."
                            : "明細は " + issuer.MaxLinesPerInvoice + " 行まで入力できます (MaxLinesPerInvoice)。");
                    }

                    return UiText.IsEnglish
                        ? "Issuer: " + issuer.Name + " / Registration No. " + issuer.RegistrationNumber
                        : "発行元: " + issuer.Name + " / 登録番号 " + issuer.RegistrationNumber;
                }))
                {
                    return result;
                }

                if (!Run(result, "com", () =>
                {
                    document = BuildDocument(invoiceNumber, now, request, issuer);
                    return string.Join(" / ", document.TaxSummaries.Select(s => UiText.IsEnglish
                        ? s.RatePercent + "% taxable ¥" + s.TaxableAmount.ToString("N0") + " → tax ¥" + s.Tax.ToString("N0")
                        : s.RatePercent + "% 対象 ￥" + s.TaxableAmount.ToString("N0") + " → 消費税 ￥" + s.Tax.ToString("N0")));
                }))
                {
                    return result;
                }

                if (!Run(result, "tool", () =>
                {
                    tempPdf = Path.Combine(Path.GetTempPath(), invoiceNumber + ".pdf");
                    var cli = ReportWriterCli.RenderInvoice(document, tempPdf);
                    return cli.StandardOutput;
                }))
                {
                    return result;
                }

                if (!Run(result, "drive", () =>
                {
                    var saved = _share.Save(tempPdf, new InvoiceRecord
                    {
                        InvoiceNumber = invoiceNumber,
                        Month = now.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                        PdfFileName = invoiceNumber + ".pdf",
                        CustomerName = request.CustomerName,
                        Subject = request.Subject,
                        TotalAmount = document.TotalAmount,
                        IssuedAt = now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                        IssuedBy = Environment.MachineName,
                        InstanceId = ShortInstanceId(),
                    });
                    record = saved;
                    return Path.Combine(_share.Root, saved.Month, saved.PdfFileName);
                }))
                {
                    return result;
                }

                if (!Run(result, "msmq", () =>
                {
                    _queue.Publish(record);
                    return UiText.IsEnglish
                        ? "Sent a message with label " + record.InvoiceNumber + "."
                        : "ラベル " + record.InvoiceNumber + " のメッセージを送信しました。";
                }))
                {
                    return result;
                }

                result.Record = record;
                return result;
            }
            finally
            {
                if (tempPdf != null && File.Exists(tempPdf))
                {
                    File.Delete(tempPdf);
                }
            }
        }

        public static ReportDocument BuildDocument(string invoiceNumber, DateTime issuedAt, InvoiceRequest request, IssuerSettings issuer)
        {
            var lines = request.Lines.Select(l => new ReportLine
            {
                Description = l.Description,
                Quantity = l.Quantity,
                UnitPrice = l.UnitPrice,
                Amount = l.Amount,
                TaxRatePercent = l.TaxCategory == TaxEngine.ReducedRate ? 8 : 10,
            }).ToList();

            var summaries = new List<ReportTaxSummary>();
            using (var engine = new TaxEngine())
            {
                foreach (var group in request.Lines.GroupBy(l => l.TaxCategory).OrderBy(g => g.Key))
                {
                    var taxable = group.Sum(l => l.Amount);
                    summaries.Add(new ReportTaxSummary
                    {
                        RatePercent = engine.GetRatePercent(group.Key),
                        TaxableAmount = taxable,
                        Tax = engine.CalcTax(taxable, group.Key),
                    });
                }
            }

            var note = string.IsNullOrWhiteSpace(issuer.BankAccount)
                ? request.Note
                : UiText.T("お振込先: ", "Bank account: ") + issuer.BankAccount + (string.IsNullOrWhiteSpace(request.Note) ? string.Empty : "\n" + request.Note);

            return new ReportDocument
            {
                InvoiceNumber = invoiceNumber,
                IssueDate = issuedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                DueDate = request.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                CustomerName = request.CustomerName,
                Subject = request.Subject,
                Issuer = new ReportIssuer
                {
                    Name = issuer.Name,
                    RegistrationNumber = issuer.RegistrationNumber,
                    Address = issuer.Address,
                    Phone = issuer.Phone,
                },
                Lines = lines,
                TaxSummaries = summaries,
                TotalAmount = summaries.Sum(s => s.TaxableAmount + s.Tax),
                Note = note,
            };
        }

        public static string NewInvoiceNumber(DateTime now)
        {
            var bytes = new byte[2];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }

            return "INV-" + now.ToString("yyMMdd-HHmmss", CultureInfo.InvariantCulture)
                + Alphabet[bytes[0] % Alphabet.Length] + Alphabet[bytes[1] % Alphabet.Length];
        }

        public static string ShortInstanceId()
        {
            var id = Environment.GetEnvironmentVariable("WEBSITE_INSTANCE_ID");
            return string.IsNullOrEmpty(id) ? null : id.Substring(0, Math.Min(8, id.Length));
        }

        private static bool Run(IssueResult result, string stepId, Func<string> action)
        {
            var step = result.Steps.First(s => s.Id == stepId);
            var stopwatch = Stopwatch.StartNew();
            try
            {
                step.Message = action();
                step.Status = StepStatus.Succeeded;
                return true;
            }
            catch (Exception ex)
            {
                step.Status = StepStatus.Failed;
                step.ErrorType = ex.GetType().FullName;
                step.Message = ex.Message;
                foreach (var rest in result.Steps.SkipWhile(s => s.Id != stepId).Skip(1))
                {
                    rest.Status = StepStatus.Skipped;
                }

                return false;
            }
            finally
            {
                step.ElapsedMs = stopwatch.ElapsedMilliseconds;
            }
        }
    }
}
