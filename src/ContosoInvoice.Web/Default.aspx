<%@ Page Title="移行ダッシュボード" Language="C#" MasterPageFile="~/Site.Master" AutoEventWireup="true" CodeBehind="Default.aspx.cs" Inherits="ContosoInvoice.Web.DefaultPage" %>
<%@ MasterType VirtualPath="~/Site.Master" %>

<asp:Content ID="Main" ContentPlaceHolderID="MainContent" runat="server">
    <section class="hero">
        <p class="eyebrow"><%: UiText.T("Azure App Service Managed Instance デモ", "Azure App Service Managed Instance demo") %></p>
        <h1><%: UiText.T("オンプレミス前提の Web Forms アプリを、", "Run an on-premises Web Forms app") %><br /><%: UiText.T("コードを変えずに App Service で動かす", "on App Service without code changes") %></h1>
        <p class="lead" id="evidence-description">
            <%: UiText.T("同じアプリ パッケージを、通常の App Service と Managed Instance に配置して比較するデモです。", "This demo deploys the same app package to regular App Service and to Managed Instance and compares them.") %>
            <%: UiText.T("接続できた環境でレジストリの読み取り、ファイルの読み書き、CLI・COM の呼び出しなどを実行し、結果を表示します。", "In each reachable environment, it reads the registry, writes files, calls the CLI and COM, and shows the results.") %>
        </p>
        <p id="evidence-notice" class="evidence-notice" hidden="hidden"></p>
        <div class="hero-actions">
            <button type="button" id="rerun" class="btn btn-ghost"><%: UiText.T("もう一度チェックする", "Run checks again") %></button>
            <span id="updated" class="muted"></span>
        </div>
    </section>

    <section id="env-strip" class="env-strip" aria-label="<%: UiText.T("環境ごとの結果", "Results by environment") %>"></section>

    <section class="arch" aria-labelledby="arch-title">
        <h2 id="arch-title" class="section-title"><%: UiText.T("Managed Instance がオンプレミスの前提を満たすしくみ", "How Managed Instance meets the on-premises prerequisites") %></h2>
        <div id="arch" class="arch-grid"></div>
    </section>

    <section aria-labelledby="matrix-title">
        <h2 id="matrix-title" class="section-title"><%: UiText.T("移行の障壁と、それぞれの環境での実行結果", "Migration blockers and results in each environment") %></h2>
        <div id="matrix" class="matrix" aria-live="polite"></div>
    </section>

    <div id="dashboard" hidden="hidden"
         data-api="<%: ResolveUrl("~/api/checks.ashx") %>"
         data-compare="<%: CompareApiUrl %>"></div>
</asp:Content>

<asp:Content ID="PageScripts" ContentPlaceHolderID="Scripts" runat="server">
    <script src="<%: ResolveUrl("~/Scripts/dashboard.js") %>?v=3"></script>
</asp:Content>
