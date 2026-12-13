using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web;
using System.Web.UI;
using System.Web.UI.WebControls;
using ContosoInvoice.Web.Legacy;

namespace ContosoInvoice.Web
{
    public partial class InvoicesPage : Page
    {
        private const int LineRows = 6;

        private readonly InvoiceShare _share = new InvoiceShare();
        private readonly InvoiceEventQueue _queue = new InvoiceEventQueue();

        protected override void InitializeCulture()
        {
            UiText.ApplyCulture();
            base.InitializeCulture();
        }

        protected override void OnInit(EventArgs e)
        {
            if (UiText.IsEnglish)
            {
                ApplyEnglishControlText();
            }

            base.OnInit(e);
        }

        protected void Page_Load(object sender, EventArgs e)
        {
            if (UiText.IsEnglish)
            {
                Title = "Invoicing";
            }

            Master.BodyCssClass = "theme-light";
            Master.ActiveNav = "invoices";
            ShareRootText.Text = HttpUtility.HtmlEncode(_share.Root);
            QueuePathText.Text = HttpUtility.HtmlEncode(_queue.Path);

            if (!IsPostBack)
            {
                var today = DateTime.Today;
                if (UiText.IsEnglish)
                {
                    CustomerName.Text = "Northwind Traders Co., Ltd.";
                    Subject.Text = "System maintenance for " + today.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("en-US"));
                }
                else
                {
                    CustomerName.Text = "ノースウィンド商事株式会社";
                    Subject.Text = today.ToString("yyyy年M月", CultureInfo.GetCultureInfo("ja-JP")) + "分 システム保守費用";
                }

                DueDate.Text = new DateTime(today.Year, today.Month, 1).AddMonths(2).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                LinesRepeater.DataSource = DefaultLines();
                LinesRepeater.DataBind();
                ShowSteps(InvoiceService.PlannedSteps(_share, _queue));
            }
        }

        protected override void OnPreRender(EventArgs e)
        {
            BindIssuedInvoices();
            BindQueue();
            base.OnPreRender(e);
        }

        protected void LinesRepeater_ItemDataBound(object sender, RepeaterItemEventArgs e)
        {
            var line = e.Item.DataItem as InvoiceLineInput;
            if (line == null)
            {
                return;
            }

            ((DropDownList)e.Item.FindControl("TaxCategory")).SelectedValue = line.TaxCategory.ToString(CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(line.Description))
            {
                ((TextBox)e.Item.FindControl("Quantity")).Text = string.Empty;
                ((TextBox)e.Item.FindControl("UnitPrice")).Text = string.Empty;
            }
        }

        protected void IssueButton_Click(object sender, EventArgs e)
        {
            if (!Page.IsValid)
            {
                ShowSteps(InvoiceService.PlannedSteps(_share, _queue));
                return;
            }

            var errors = new List<string>();
            var request = ReadRequest(errors);
            if (errors.Count > 0)
            {
                foreach (var error in errors)
                {
                    Page.Validators.Add(new CustomValidator { IsValid = false, ErrorMessage = error, Display = ValidatorDisplay.None });
                }

                ShowSteps(InvoiceService.PlannedSteps(_share, _queue));
                return;
            }

            var result = new InvoiceService(_share, _queue).Issue(request);
            ShowSteps(result.Steps);
            ResultPanel.Visible = true;

            if (result.Succeeded)
            {
                var record = result.Record;
                ResultPanel.CssClass = "result result-ok";
                var savedPath = HttpUtility.HtmlEncode(System.IO.Path.Combine(_share.Root, record.Month, record.PdfFileName));
                var total = record.TotalAmount.ToString("N0", CultureInfo.InvariantCulture);
                ResultText.Text = UiText.IsEnglish
                    ? "<p><strong>Invoice " + HttpUtility.HtmlEncode(record.InvoiceNumber) + " has been issued.</strong><br />"
                        + "Saved to: <code>" + savedPath + "</code><br />"
                        + "Total (incl. tax): &#165;" + total + "</p>"
                    : "<p><strong>請求書 " + HttpUtility.HtmlEncode(record.InvoiceNumber) + " を発行しました。</strong><br />"
                        + "保存先: <code>" + savedPath + "</code><br />"
                        + "合計金額 (税込): ￥" + total + "</p>";
                PdfLink.NavigateUrl = "~/Download.ashx?m=" + HttpUtility.UrlEncode(record.Month) + "&f=" + HttpUtility.UrlEncode(record.PdfFileName);
                PdfLink.Visible = true;
            }
            else
            {
                var failed = result.Steps.First(s => s.Status == StepStatus.Failed);
                var index = result.Steps.IndexOf(failed) + 1;
                ResultPanel.CssClass = "result result-ng";
                ResultText.Text = UiText.IsEnglish
                    ? "<p><strong>Processing stopped at step " + index + ": " + HttpUtility.HtmlEncode(failed.Title) + ".</strong><br />"
                        + "This step depends on OS configuration provided by " + HttpUtility.HtmlEncode(failed.Mechanism) + ".</p>"
                    : "<p><strong>手順 " + index + "「" + HttpUtility.HtmlEncode(failed.Title) + "」で処理が止まりました。</strong><br />"
                        + "この手順は「" + HttpUtility.HtmlEncode(failed.Mechanism) + "」で用意する OS 側の設定に依存しています。</p>";
                PdfLink.Visible = false;
            }
        }

        protected string FormatElapsed(object dataItem)
        {
            var step = dataItem as PipelineStep;
            if (step == null || (step.Status != StepStatus.Succeeded && step.Status != StepStatus.Failed))
            {
                return string.Empty;
            }

            return step.ElapsedMs.ToString("N0", CultureInfo.InvariantCulture) + " ms";
        }

        private static List<InvoiceLineInput> DefaultLines()
        {
            var lines = new List<InvoiceLineInput>
            {
                new InvoiceLineInput { Description = UiText.T("業務システム保守サービス (月額)", "System maintenance (monthly)"), Quantity = 1, UnitPrice = 120000, TaxCategory = TaxEngine.StandardRate },
                new InvoiceLineInput { Description = UiText.T("帳票サーバー ライセンス更新", "Report server license renewal"), Quantity = 2, UnitPrice = 45000, TaxCategory = TaxEngine.StandardRate },
                new InvoiceLineInput { Description = UiText.T("定例会議用 お弁当", "Boxed lunch (regular meeting)"), Quantity = 12, UnitPrice = 980, TaxCategory = TaxEngine.ReducedRate },
                new InvoiceLineInput { Description = UiText.T("ペットボトル茶", "Bottled green tea"), Quantity = 12, UnitPrice = 140, TaxCategory = TaxEngine.ReducedRate },
            };

            while (lines.Count < LineRows)
            {
                lines.Add(new InvoiceLineInput { TaxCategory = TaxEngine.StandardRate });
            }

            return lines;
        }

        private InvoiceRequest ReadRequest(List<string> errors)
        {
            var request = new InvoiceRequest
            {
                CustomerName = CustomerName.Text.Trim(),
                Subject = Subject.Text.Trim(),
                Note = Note.Text.Trim(),
            };

            DateTime dueDate;
            if (DateTime.TryParseExact(DueDate.Text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dueDate))
            {
                request.DueDate = dueDate;
            }
            else
            {
                errors.Add(UiText.T("お支払期限の日付が正しくありません。", "The due date is not a valid date."));
            }

            var row = 0;
            foreach (RepeaterItem item in LinesRepeater.Items)
            {
                row++;
                var description = ((TextBox)item.FindControl("Description")).Text.Trim();
                if (description.Length == 0)
                {
                    continue;
                }

                int quantity;
                long unitPrice;
                var quantityText = ((TextBox)item.FindControl("Quantity")).Text.Trim();
                var priceText = ((TextBox)item.FindControl("UnitPrice")).Text.Trim();
                if (!int.TryParse(quantityText, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out quantity) || quantity < 1 || quantity > 99999)
                {
                    errors.Add(UiText.IsEnglish ? "Row " + row + ": enter a whole number from 1 to 99,999 for the quantity." : row + " 行目の数量は 1 ～ 99,999 の整数で入力してください。");
                    continue;
                }

                if (!long.TryParse(priceText, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out unitPrice) || unitPrice < 0 || unitPrice > 999999999)
                {
                    errors.Add(UiText.IsEnglish ? "Row " + row + ": enter a whole number from 0 to 999,999,999 for the unit price." : row + " 行目の単価は 0 ～ 999,999,999 の整数で入力してください。");
                    continue;
                }

                request.Lines.Add(new InvoiceLineInput
                {
                    Description = description,
                    Quantity = quantity,
                    UnitPrice = unitPrice,
                    TaxCategory = int.Parse(((DropDownList)item.FindControl("TaxCategory")).SelectedValue, CultureInfo.InvariantCulture),
                });
            }

            if (request.Lines.Count == 0)
            {
                errors.Add(UiText.T("明細を 1 行以上入力してください。", "Enter at least one line item."));
            }

            return request;
        }

        /// <summary>英語表示のときに、マークアップに日本語で書いてあるサーバー コントロールの文言を差し替える。</summary>
        private void ApplyEnglishControlText()
        {
            CustomerNameRequired.ErrorMessage = "Enter the customer name.";
            DueDateRequired.ErrorMessage = "Enter the due date.";
            IssueButton.Text = "Issue invoice";
            PdfLink.Text = "Open PDF";
            LinesRepeater.ItemCreated += (sender, e) =>
            {
                var taxCategory = e.Item.FindControl("TaxCategory") as DropDownList;
                if (taxCategory != null)
                {
                    taxCategory.Items.FindByValue("2").Text = "8% (reduced)";
                }
            };

            IssuedGrid.EmptyDataText = "No invoices yet.";
            SetHeaders(IssuedGrid, "Invoice No.", "Customer", "Amount (incl. tax)", "Issued at", "Issuing instance");
            ((BoundField)IssuedGrid.Columns[2]).DataFormatString = "\u00A5{0:N0}";
            QueueGrid.EmptyDataText = "No messages in the queue.";
            SetHeaders(QueueGrid, "Label", "Arrived at", "Body");
        }

        private static void SetHeaders(GridView grid, params string[] headers)
        {
            for (var i = 0; i < headers.Length; i++)
            {
                grid.Columns[i].HeaderText = headers[i];
            }
        }

        private void ShowSteps(IEnumerable<PipelineStep> steps)
        {
            StepsRepeater.DataSource = steps;
            StepsRepeater.DataBind();
        }

        private void BindIssuedInvoices()
        {
            try
            {
                IssuedGrid.DataSource = _share.ListRecent(10);
                IssuedGrid.DataBind();
            }
            catch (Exception ex)
            {
                IssuedGrid.Visible = false;
                ShareError.Visible = true;
                ShareError.Text = HttpUtility.HtmlEncode(ex.GetType().Name + ": " + ex.Message);
            }
        }

        private void BindQueue()
        {
            try
            {
                QueueGrid.DataSource = _queue.Describe(5).Recent;
                QueueGrid.DataBind();
            }
            catch (Exception ex)
            {
                QueueGrid.Visible = false;
                QueueError.Visible = true;
                QueueError.Text = HttpUtility.HtmlEncode(ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
