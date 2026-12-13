<%@ Page Title="請求書発行" Language="C#" MasterPageFile="~/Site.Master" AutoEventWireup="true" CodeBehind="Invoices.aspx.cs" Inherits="ContosoInvoice.Web.InvoicesPage" %>
<%@ MasterType VirtualPath="~/Site.Master" %>

<asp:Content ID="Main" ContentPlaceHolderID="MainContent" runat="server">
    <div class="page-head">
        <h1><%: UiText.T("請求書発行", "Invoicing") %></h1>
        <p>
            <%: UiText.T("入力した内容から適格請求書の PDF を作成し、共有フォルダーへ保存して基幹システムへ通知します。", "Creates a qualified invoice PDF from the details you enter, saves it to the shared folder, and notifies the core business system.") %>
            <%: UiText.T("右側の「処理の流れ」に、各手順がどの OS 機能に依存しているかと、実行結果を表示します。", "The Processing steps panel on the right shows the OS feature each step depends on and its result.") %>
        </p>
    </div>

    <div class="invoice-layout">
        <section class="card form-card" aria-labelledby="form-title">
            <h2 id="form-title"><%: UiText.T("請求内容", "Invoice details") %></h2>
            <asp:ValidationSummary ID="ErrorSummary" runat="server" CssClass="validation" DisplayMode="BulletList" />

            <div class="form-grid">
                <label for="<%= CustomerName.ClientID %>"><%: UiText.T("得意先名", "Customer") %></label>
                <div>
                    <asp:TextBox ID="CustomerName" runat="server" MaxLength="40" CssClass="input" />
                    <asp:RequiredFieldValidator ID="CustomerNameRequired" runat="server" ControlToValidate="CustomerName"
                        ErrorMessage="得意先名を入力してください。" Display="None" />
                </div>

                <label for="<%= Subject.ClientID %>"><%: UiText.T("件名", "Subject") %></label>
                <asp:TextBox ID="Subject" runat="server" MaxLength="40" CssClass="input" />

                <label for="<%= DueDate.ClientID %>"><%: UiText.T("お支払期限", "Due date") %></label>
                <div>
                    <asp:TextBox ID="DueDate" runat="server" TextMode="Date" CssClass="input input-date" />
                    <asp:RequiredFieldValidator ID="DueDateRequired" runat="server" ControlToValidate="DueDate"
                        ErrorMessage="お支払期限を入力してください。" Display="None" />
                </div>
            </div>

            <table class="lines">
                <thead>
                    <tr>
                        <th class="col-desc"><%: UiText.T("品目・内容", "Description") %></th>
                        <th class="col-qty"><%: UiText.T("数量", "Qty") %></th>
                        <th class="col-price"><%: UiText.T("単価 (税抜)", "Price (excl. tax)") %></th>
                        <th class="col-tax"><%: UiText.T("税率", "Tax rate") %></th>
                    </tr>
                </thead>
                <tbody>
                    <asp:Repeater ID="LinesRepeater" runat="server" OnItemDataBound="LinesRepeater_ItemDataBound">
                        <ItemTemplate>
                            <tr>
                                <td><asp:TextBox ID="Description" runat="server" MaxLength="30" CssClass="input" Text='<%# Eval("Description") %>' /></td>
                                <td><asp:TextBox ID="Quantity" runat="server" MaxLength="5" CssClass="input num" Text='<%# Eval("Quantity") %>' /></td>
                                <td><asp:TextBox ID="UnitPrice" runat="server" MaxLength="9" CssClass="input num" Text='<%# Eval("UnitPrice") %>' /></td>
                                <td>
                                    <asp:DropDownList ID="TaxCategory" runat="server" CssClass="input">
                                        <asp:ListItem Value="1" Text="10%" />
                                        <asp:ListItem Value="2" Text="8% (軽減)" />
                                    </asp:DropDownList>
                                </td>
                            </tr>
                        </ItemTemplate>
                    </asp:Repeater>
                </tbody>
            </table>

            <label class="block-label" for="<%= Note.ClientID %>"><%: UiText.T("備考", "Notes") %></label>
            <asp:TextBox ID="Note" runat="server" TextMode="MultiLine" Rows="2" MaxLength="200" CssClass="input" />

            <div class="form-actions">
                <asp:Button ID="IssueButton" runat="server" Text="請求書を発行する" CssClass="btn btn-primary" OnClick="IssueButton_Click" />
                <span class="muted"><%: UiText.T("品目が空の行は無視します。", "Rows without a description are ignored.") %></span>
            </div>
        </section>

        <section class="card pipeline-card" aria-labelledby="pipeline-title">
            <h2 id="pipeline-title"><%: UiText.T("処理の流れ", "Processing steps") %></h2>
            <asp:Repeater ID="StepsRepeater" runat="server">
                <HeaderTemplate><ol class="pipeline"></HeaderTemplate>
                <ItemTemplate>
                    <li class="step step-<%# Eval("Status").ToString().ToLowerInvariant() %>">
                        <span class="step-icon" aria-hidden="true"></span>
                        <div class="step-body">
                            <div class="step-title"><%#: Eval("Title") %><span class="step-time"><%#: FormatElapsed(Container.DataItem) %></span></div>
                            <code class="step-target"><%#: Eval("Target") %></code>
                            <div class="step-mechanism"><%#: Eval("Mechanism") %></div>
                            <asp:PlaceHolder runat="server" Visible='<%# Eval("Message") != null %>'>
                                <pre class="step-message"><%#: Eval("Message") %></pre>
                            </asp:PlaceHolder>
                            <asp:PlaceHolder runat="server" Visible='<%# Eval("ErrorType") != null %>'>
                                <div class="step-error-type"><%#: Eval("ErrorType") %></div>
                            </asp:PlaceHolder>
                        </div>
                    </li>
                </ItemTemplate>
                <FooterTemplate></ol></FooterTemplate>
            </asp:Repeater>

            <asp:Panel ID="ResultPanel" runat="server" Visible="false" CssClass="result">
                <asp:Literal ID="ResultText" runat="server" />
                <asp:HyperLink ID="PdfLink" runat="server" Target="_blank" CssClass="btn btn-primary" Visible="false">PDF を開く</asp:HyperLink>
            </asp:Panel>
        </section>
    </div>

    <section class="card" aria-labelledby="issued-title">
        <h2 id="issued-title"><%: UiText.T("発行済みの請求書", "Issued invoices") %> <small><asp:Literal ID="ShareRootText" runat="server" /></small></h2>
        <asp:Label ID="ShareError" runat="server" CssClass="inline-error" Visible="false" />
        <asp:GridView ID="IssuedGrid" runat="server" AutoGenerateColumns="false" CssClass="grid" GridLines="None"
            EmptyDataText="まだ請求書はありません。" UseAccessibleHeader="true">
            <Columns>
                <asp:HyperLinkField HeaderText="請求書番号" DataTextField="InvoiceNumber" DataNavigateUrlFields="Month,PdfFileName"
                    DataNavigateUrlFormatString="~/Download.ashx?m={0}&amp;f={1}" Target="_blank" />
                <asp:BoundField HeaderText="得意先" DataField="CustomerName" />
                <asp:BoundField HeaderText="金額 (税込)" DataField="TotalAmount" DataFormatString="￥{0:N0}" ItemStyle-CssClass="num" HeaderStyle-CssClass="num" />
                <asp:BoundField HeaderText="発行日時" DataField="IssuedAt" />
                <asp:BoundField HeaderText="発行したインスタンス" DataField="IssuedBy" />
            </Columns>
        </asp:GridView>
    </section>

    <section class="card" aria-labelledby="queue-title">
        <h2 id="queue-title"><%: UiText.T("MSMQ の送信履歴", "MSMQ message history") %> <small><asp:Literal ID="QueuePathText" runat="server" /></small></h2>
        <asp:Label ID="QueueError" runat="server" CssClass="inline-error" Visible="false" />
        <asp:GridView ID="QueueGrid" runat="server" AutoGenerateColumns="false" CssClass="grid" GridLines="None"
            EmptyDataText="キューにメッセージはありません。" UseAccessibleHeader="true">
            <Columns>
                <asp:BoundField HeaderText="ラベル" DataField="Label" />
                <asp:BoundField HeaderText="到着日時" DataField="ArrivedTime" DataFormatString="{0:yyyy-MM-dd HH:mm:ss}" />
                <asp:BoundField HeaderText="本文" DataField="Body" ItemStyle-CssClass="mono small" />
            </Columns>
        </asp:GridView>
    </section>
</asp:Content>
