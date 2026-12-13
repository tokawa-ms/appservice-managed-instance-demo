using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Web;
using System.Web.Script.Serialization;
using ContosoInvoice.Web.Legacy;
using Microsoft.Win32;

namespace ContosoInvoice.Web.Diagnostics
{
    public sealed class SetupStatus
    {
        public string ScriptVersion { get; set; }
        public string ComputerName { get; set; }
        public string StartedAt { get; set; }
        public string CompletedAt { get; set; }
        public string Result { get; set; }
        public List<SetupStep> Steps { get; set; }
    }

    public sealed class SetupStep
    {
        public string Name { get; set; }
        public string Status { get; set; }
        public string Detail { get; set; }
        public double Seconds { get; set; }
    }

    /// <summary>
    /// オンプレミス前提の依存先が、このホストで実際に使えるかを確認する。
    /// 判定はすべて業務コードと同じクラスを実際に呼び出した結果で行い、推測では判定しない。
    /// </summary>
    public static class EnvironmentChecks
    {
        public const string SetupStatusPath = @"C:\ContosoSetup\setup-status.json";
        public const string SetupLogPath = @"C:\ContosoSetup\install.log";
        public const string PlatformScriptLogRoot = @"C:\InstallScripts";

        private static readonly HashSet<string> AdapterValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "IssuerName", "IssuerRegistrationNo", "DbConnectionString", "MaxLinesPerInvoice", "LicenseKey",
        };

        public static CheckReport RunAll()
        {
            var checks = new List<CheckResult>
            {
                Baseline(),
                SharedDrive(),
                RegistryConfiguration(),
                ThirdPartyTool(),
                ComComponent(),
                MessageQueueFeature(),
                SetupScript(),
            };

            for (var i = 0; i < checks.Count; i++)
            {
                checks[i].Order = i;
            }

            return new CheckReport
            {
                GeneratedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
                Hosting = HostingInfo.Current(),
                Checks = checks,
                OkCount = checks.Count(c => c.Status == "ok"),
                Total = checks.Count,
            };
        }

        private static CheckResult Run(CheckResult check, Action<CheckResult> body)
        {
            var stopwatch = Stopwatch.StartNew();
            try
            {
                body(check);
                if (check.Status == null)
                {
                    check.Status = "ok";
                    check.Summary = check.Summary ?? check.OkSummary;
                }
            }
            catch (Exception ex)
            {
                check.Status = "ng";
                check.Summary = check.FailSummary;
                check.Error = CheckError.From(ex);
            }
            finally
            {
                check.ElapsedMs = stopwatch.ElapsedMilliseconds;
            }

            return check;
        }

        private static CheckResult Baseline()
        {
            var check = new CheckResult
            {
                Id = "webforms",
                Legacy = UiText.T("ASP.NET Web Forms アプリ本体", "The ASP.NET Web Forms app itself"),
                LegacyDetail = UiText.T("2009 年に構築した .NET Framework の Web Forms アプリ。画面と業務ロジックのコードは移行前のまま。", "A .NET Framework Web Forms app built in 2009. The UI and business logic code are unchanged from before the migration."),
                Feature = UiText.T("App Service (Windows) の標準機能", "Built-in App Service (Windows) support"),
                FeatureDetail = UiText.T(".NET Framework 4.8 のランタイムは、通常の App Service にも用意されている。", "Regular App Service also provides the .NET Framework 4.8 runtime."),
                OkSummary = UiText.T("アプリ本体は動作しています。違いが出るのは、OS 側の設定に依存する部分です。", "The app itself runs. The differences appear in the parts that depend on OS configuration."),
                FailSummary = UiText.T("アプリ本体の情報を取得できませんでした。", "Could not get information about the app itself."),
            };

            return Run(check, c =>
            {
                var hosting = HostingInfo.Current();
                c.Facts.Add(new CheckFact(".NET Framework", hosting.NetFramework));
                c.Facts.Add(new CheckFact(UiText.T("ワーカー プロセス", "Worker process"), hosting.Process));
                c.Facts.Add(new CheckFact(UiText.T("IIS パイプライン", "IIS pipeline"), HttpRuntime.UsingIntegratedPipeline ? UiText.T("統合モード", "Integrated") : UiText.T("クラシック モード", "Classic")));
                c.Facts.Add(new CheckFact(UiText.T("実行 ID", "Process identity"), hosting.Identity, true));
                c.Facts.Add(new CheckFact(UiText.T("タイム ゾーン", "Time zone"), hosting.TimeZone));
            });
        }

        private static CheckResult SharedDrive()
        {
            var share = new InvoiceShare();
            var check = new CheckResult
            {
                Id = "drive",
                Legacy = UiText.T("ドライブ文字・ファイル共有", "Drive letter and file share"),
                LegacyDetail = UiText.IsEnglish
                    ? "Invoice PDFs are saved to a file server share mapped to Z:. The path " + share.Root + " is hard-coded in Web.config."
                    : "請求書 PDF はファイル サーバーを Z: にマップした共有へ保存する。保存先は Web.config に " + share.Root + " と固定で書かれている。",
                Feature = UiText.T("ストレージ マウント", "Storage mount"),
                FeatureDetail = UiText.T("Azure Files の共有をドライブ文字 Z: でマウントする。接続文字列は Key Vault から取得する。", "Mounts an Azure Files share as drive Z:. The connection string comes from Key Vault."),
                OkSummary = UiText.IsEnglish
                    ? "Wrote to " + share.DriveRoot + " and read the data back."
                    : share.DriveRoot + " への書き込みと読み戻しに成功しました。",
                FailSummary = UiText.IsEnglish
                    ? "Failed to read or write " + share.DriveRoot + ". Check the exception details."
                    : share.DriveRoot + " の読み書きに失敗しました。例外の詳細を確認してください。",
            };

            return Run(check, c =>
            {
                c.Facts.Add(new CheckFact(UiText.T("保存先 (Web.config)", "Save location (Web.config)"), share.Root, true));
                var stopwatch = Stopwatch.StartNew();
                var beats = share.WriteHeartbeat();
                var writeMs = stopwatch.ElapsedMilliseconds;
                var drive = share.DescribeDrive();

                c.Facts.Add(new CheckFact(UiText.T("ドライブ", "Drive"), drive.Name + " (" + drive.DriveType + (drive.Format == null ? string.Empty : ", " + drive.Format) + ")"));
                c.Facts.Add(new CheckFact(UiText.T("書き込みテスト", "Write test"), writeMs + " ms  →  " + Path.Combine(share.DriveRoot, "_heartbeat", Environment.MachineName + ".txt"), true));
                c.Facts.Add(new CheckFact(UiText.T("共有を使っているインスタンス", "Instances using the share"), string.Join(", ", beats.Select(b => b.Host))));
                c.Facts.Add(new CheckFact(UiText.T("保存済みの請求書", "Saved invoices"), share.CountInvoices().ToString("N0", CultureInfo.InvariantCulture) + UiText.T(" 件", string.Empty)));

                var mountType = Environment.GetEnvironmentVariable("CONTOSO_STORAGE_MOUNT_TYPE");
                c.Facts.Add(new CheckFact(UiText.T("構成上のマウント種別", "Configured mount type"), mountType ?? UiText.T("未指定 (ドライブの実測結果は上記を参照)", "Not specified (see the measured drive result above)")));
                if (mountType == "LocalStorage")
                {
                    c.Summary = UiText.IsEnglish
                        ? "Read and write on " + share.DriveRoot + " succeeded, but it is configured as temporary storage. It is not shared across instances and is not kept after a restart."
                        : share.DriveRoot + " の読み書きに成功しました。ただし構成は一時ストレージです。インスタンス間の共有・再起動後の保持はできません。";
                }

                if (drive.TotalBytes > 0)
                {
                    var used = drive.TotalBytes - drive.FreeBytes;
                    c.Gauge = new CheckGauge
                    {
                        Label = UiText.T("共有の使用量", "Share usage"),
                        Ratio = (double)used / drive.TotalBytes,
                        Text = FormatBytes(used) + " / " + FormatBytes(drive.TotalBytes),
                    };
                }

                c.ItemsTitle = UiText.T("共有上の請求書 (新しい順)", "Invoices on the share (newest first)");
                foreach (var record in share.ListRecent(4))
                {
                    c.Items.Add(new CheckItem
                    {
                        Title = record.InvoiceNumber,
                        Subtitle = record.CustomerName + UiText.T("  ￥", "  ¥") + record.TotalAmount.ToString("N0", CultureInfo.InvariantCulture),
                        Meta = record.IssuedAt.Replace('T', ' ') + "  /  " + record.IssuedBy,
                    });
                }
            });
        }

        private static CheckResult RegistryConfiguration()
        {
            var check = new CheckResult
            {
                Id = "registry",
                Legacy = UiText.T("レジストリを使う構成", "Configuration in the registry"),
                LegacyDetail = UiText.IsEnglish
                    ? "The issuer's company name, registration number, and DB connection string are read from " + LegacySettings.DisplayPath + "."
                    : "発行元の社名・登録番号・DB 接続文字列は " + LegacySettings.DisplayPath + " から読む。",
                Feature = UiText.T("レジストリ アダプター + Key Vault", "Registry adapter + Key Vault"),
                FeatureDetail = UiText.T("Key Vault のシークレットを、プランのレジストリ アダプターが HKLM に書き込む。秘密値はアプリの設定やコードに置かない。", "The plan's registry adapters write Key Vault secrets to HKLM. Secrets stay out of app settings and code."),
                OkSummary = UiText.T("アプリが必要とする値がすべてそろっています。", "All the values the app needs are present."),
                FailSummary = UiText.T("レジストリから必要な構成を読み込めません。例外の詳細を確認してください。", "Cannot read the required configuration from the registry. Check the exception details."),
            };

            return Run(check, c =>
            {
                c.Facts.Add(new CheckFact(UiText.T("キー", "Key"), LegacySettings.DisplayPath, true));
                var values = LegacySettings.ReadAll(LegacySettings.KeyPath);
                if (values == null)
                {
                    throw new LegacyDependencyException(UiText.IsEnglish
                        ? "The registry key " + LegacySettings.DisplayPath + " does not exist."
                        : "レジストリ キー " + LegacySettings.DisplayPath + " が存在しません。");
                }

                c.ItemsTitle = UiText.T("レジストリの値 (秘密値はマスク表示)", "Registry values (secrets are masked)");
                foreach (var value in values)
                {
                    c.Items.Add(new CheckItem
                    {
                        Title = value.Name,
                        Subtitle = value.Display,
                        Meta = value.Kind,
                        Badge = AdapterValues.Contains(value.Name) ? "Key Vault" : UiText.T("構成スクリプト", "Config script"),
                    });
                }

                LegacySettings.Load();
            });
        }

        private static CheckResult ThirdPartyTool()
        {
            var check = new CheckResult
            {
                Id = "tool",
                Legacy = UiText.T("他社製コマンドライン ツール (MSI)", "Third-party command-line tool (MSI)"),
                LegacyDetail = UiText.T("PDF 作成は Fabrikam ReportWriter の frwcli.exe に任せている。MSI で Program Files にインストールし、ライセンス キーは HKLM に置く決まり。", "PDFs are created by frwcli.exe from Fabrikam ReportWriter. It is installed into Program Files from an MSI, and its license key must be in HKLM."),
                Feature = UiText.T("構成スクリプト (MSI のサイレント インストール)", "Configuration script (silent MSI install)"),
                FeatureDetail = UiText.T("Install.ps1 が msiexec /qn で MSI をインストールする。ライセンス キーはレジストリ アダプター経由で Key Vault から配る。", "Install.ps1 installs the MSI with msiexec /qn. A registry adapter delivers the license key from Key Vault."),
                OkSummary = UiText.T("インストール済みの frwcli.exe で診断用 PDF を実際に生成できました。", "The installed frwcli.exe generated a diagnostic PDF."),
                FailSummary = UiText.T("外部ツールの起動または PDF の生成に失敗しました。例外の詳細を確認してください。", "Failed to start the external tool or generate the PDF. Check the exception details."),
            };

            return Run(check, c =>
            {
                c.Facts.Add(new CheckFact(UiText.T("インストール情報", "Install info"), @"HKLM\" + ReportWriterCli.RegistryPath, true));
                var installation = ReportWriterCli.Locate();
                c.Facts.Add(new CheckFact(UiText.T("実行ファイル", "Executable"), installation.ExePath, true));

                var msi = ReportWriterCli.FindMsiRegistration();
                if (msi != null)
                {
                    c.Facts.Add(new CheckFact(UiText.T("MSI 製品", "MSI product"), msi.DisplayName + " " + msi.DisplayVersion + " (" + msi.Publisher + ")"));
                    c.Facts.Add(new CheckFact("ProductCode", msi.ProductCode, true));
                    c.Facts.Add(new CheckFact(UiText.T("インストール日", "Install date"), FormatInstallDate(msi.InstallDate)));
                }

                var license = ReadLicense();
                c.Facts.Add(new CheckFact(UiText.T("ライセンス キー", "License key"), license == null ? UiText.T("未設定", "Not set") : LegacySettings.Mask(license) + "  (Key Vault)"));

                var run = ReportWriterCli.Run(installation, "--version");
                c.ConsoleTitle = UiText.T("frwcli --version の出力 (", "frwcli --version output (") + run.ElapsedMs + " ms)";
                c.Console = "> " + run.CommandLine + Environment.NewLine + run.StandardOutput
                    + (string.IsNullOrEmpty(run.StandardError) ? string.Empty : Environment.NewLine + run.StandardError)
                    + Environment.NewLine + "(exit code " + run.ExitCode + ")";

                if (run.ExitCode != 0)
                {
                    throw new ExternalToolException(UiText.IsEnglish ? "frwcli.exe returned exit code " + run.ExitCode + "." : "frwcli.exe が終了コード " + run.ExitCode + " を返しました。", run.ExitCode);
                }

                var probePath = Path.Combine(Path.GetTempPath(), "frw-probe-" + Guid.NewGuid().ToString("N") + ".pdf");
                try
                {
                    var probe = ReportWriterCli.RenderInvoice(new ReportDocument
                    {
                        InvoiceNumber = "DIAGNOSTIC",
                        IssueDate = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        DueDate = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        CustomerName = UiText.T("診断用 (発行・保存・通知は行いません)", "Diagnostics (not issued, saved, or sent)"),
                        Subject = UiText.T("PDF 生成チェック", "PDF generation check"),
                        Issuer = new ReportIssuer { Name = "Contoso Demo", RegistrationNumber = "T1234567890123" },
                        Lines = new List<ReportLine> { new ReportLine { Description = UiText.T("診断", "Diagnostics"), Quantity = 1, UnitPrice = 100, Amount = 100, TaxRatePercent = 10 } },
                        TaxSummaries = new List<ReportTaxSummary> { new ReportTaxSummary { RatePercent = 10, TaxableAmount = 100, Tax = 10 } },
                        TotalAmount = 110,
                    }, probePath);
                    c.Console += Environment.NewLine + probe.StandardOutput;
                    c.Facts.Add(new CheckFact(UiText.T("診断用 PDF", "Diagnostic PDF"), new FileInfo(probePath).Length + UiText.T(" bytes (生成後に削除)", " bytes (deleted after creation)")));
                }
                finally
                {
                    if (File.Exists(probePath)) File.Delete(probePath);
                }

                if (msi == null)
                {
                    c.Status = "warn";
                    c.Summary = UiText.T("ツールは起動できますが、Windows Installer の登録が見つかりません。", "The tool runs, but its Windows Installer registration was not found.");
                }
            });
        }

        private static CheckResult ComComponent()
        {
            var check = new CheckResult
            {
                Id = "com",
                Legacy = UiText.T("COM コンポーネント", "COM component"),
                LegacyDetail = UiText.IsEnglish
                    ? "Consumption tax is calculated by a shared in-house COM component (ProgID: " + TaxEngine.ProgId + ") called through late binding."
                    : "消費税の計算は、社内共通部品の COM (ProgID: " + TaxEngine.ProgId + ") を遅延バインディングで呼び出す。",
                Feature = UiText.T("構成スクリプト (regasm による COM 登録)", "Configuration script (COM registration with regasm)"),
                FeatureDetail = UiText.T("Install.ps1 が DLL を配置し、regasm /codebase で HKCR に登録する。", "Install.ps1 deploys the DLL and registers it in HKCR with regasm /codebase."),
                OkSummary = UiText.T("COM オブジェクトを生成し、税額計算を呼び出せました。", "Created the COM object and called the tax calculation."),
                FailSummary = UiText.T("ProgID が登録されていないため、COM オブジェクトを生成できません。", "Cannot create the COM object because the ProgID is not registered."),
            };

            return Run(check, c =>
            {
                c.Facts.Add(new CheckFact("ProgID", TaxEngine.ProgId, true));
                var registration = TaxEngine.DescribeRegistration();
                if (registration != null)
                {
                    c.Facts.Add(new CheckFact("CLSID", registration.Clsid, true));
                    c.Facts.Add(new CheckFact("InprocServer32", registration.InprocServer, true));
                    c.Facts.Add(new CheckFact("CodeBase", registration.CodeBase, true));
                    c.Facts.Add(new CheckFact("ThreadingModel", registration.ThreadingModel));
                }

                using (var engine = new TaxEngine())
                {
                    const long amount = 12345;
                    var version = engine.Version;
                    var standard = engine.CalcTax(amount, TaxEngine.StandardRate);
                    var reduced = engine.CalcTax(amount, TaxEngine.ReducedRate);

                    c.ConsoleTitle = UiText.T("COM の呼び出し結果", "COM call results");
                    var sb = new StringBuilder();
                    sb.AppendLine("> Set calc = CreateObject(\"" + TaxEngine.ProgId + "\")");
                    sb.AppendLine("> calc.Version");
                    sb.AppendLine(version);
                    sb.AppendLine("> calc.CalcTax(" + amount + ", 1)   ' " + UiText.T("標準税率 10%", "standard rate 10%"));
                    sb.AppendLine(standard.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("> calc.CalcTax(" + amount + ", 2)   ' " + UiText.T("軽減税率 8%", "reduced rate 8%"));
                    sb.Append(reduced.ToString(CultureInfo.InvariantCulture));
                    c.Console = sb.ToString();
                }
            });
        }

        private static CheckResult MessageQueueFeature()
        {
            var queue = new InvoiceEventQueue();
            var check = new CheckResult
            {
                Id = "msmq",
                Legacy = UiText.T("Windows の機能 (MSMQ)", "Windows feature (MSMQ)"),
                LegacyDetail = UiText.T("請求書の発行は、MSMQ のプライベート キューを通じて基幹システムの夜間バッチへ通知する。", "Issued invoices are reported to the core system's nightly batch through an MSMQ private queue."),
                Feature = UiText.T("構成スクリプト (Windows 機能の有効化)", "Configuration script (enable a Windows feature)"),
                FeatureDetail = UiText.T("Install.ps1 が MSMQ を有効にし、キューの作成とアクセス権の設定まで行う。", "Install.ps1 enables MSMQ, creates the queue, and sets its permissions."),
                OkSummary = UiText.T("キューに接続できました。", "Connected to the queue."),
                FailSummary = UiText.T("MSMQ が使えないため、基幹システムへ通知できません。", "MSMQ is not available, so the core system cannot be notified."),
            };

            return Run(check, c =>
            {
                c.Facts.Add(new CheckFact(UiText.T("キュー", "Queue"), queue.Path, true));
                c.Facts.Add(new CheckFact(UiText.T("MSMQ サービス", "MSMQ service"), ServiceState("MSMQ")));

                var snapshot = queue.Describe(4);
                if (!snapshot.Exists)
                {
                    throw new LegacyDependencyException(UiText.IsEnglish ? "The queue " + queue.Path + " does not exist." : "キュー " + queue.Path + " が存在しません。");
                }

                c.Facts.Add(new CheckFact(UiText.T("キュー内のメッセージ", "Messages in the queue"), snapshot.MessageCount.ToString("N0", CultureInfo.InvariantCulture) + UiText.T(" 件", string.Empty)));
                c.ItemsTitle = UiText.T("最近のメッセージ", "Recent messages");
                foreach (var message in snapshot.Recent)
                {
                    c.Items.Add(new CheckItem
                    {
                        Title = message.Label,
                        Subtitle = Truncate(message.Body, 120),
                        Meta = message.ArrivedTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    });
                }
            });
        }

        private static CheckResult SetupScript()
        {
            var check = new CheckResult
            {
                Id = "setup",
                Legacy = UiText.T("サーバー構築手順書", "Server build runbook"),
                LegacyDetail = UiText.T("オンプレミスでは、サーバー構築時に手順書を見ながら MSI の導入や COM 登録を手作業で行っていた。", "On premises, MSI installs and COM registration were done by hand from a runbook whenever a server was built."),
                Feature = UiText.T("構成スクリプト (Install.ps1)", "Configuration script (Install.ps1)"),
                FeatureDetail = UiText.T("インスタンスが起動するたびに Install.ps1 が管理者権限で実行され、毎回同じ状態に構成される。", "Install.ps1 runs with admin rights every time an instance starts, so each instance ends up in the same state."),
                OkSummary = UiText.T("このインスタンスの起動時に、構成スクリプトが最後まで実行されています。", "The configuration script ran to completion when this instance started."),
                FailSummary = UiText.T("構成スクリプトの実行記録がありません。", "No run record for the configuration script was found."),
            };

            return Run(check, c =>
            {
                c.Facts.Add(new CheckFact(UiText.T("実行記録", "Run record"), SetupStatusPath, true));
                var status = new JavaScriptSerializer().Deserialize<SetupStatus>(File.ReadAllText(SetupStatusPath, Encoding.UTF8));
                c.Facts.Add(new CheckFact(UiText.T("実行したホスト", "Host"), status.ComputerName));
                c.Facts.Add(new CheckFact(UiText.T("開始", "Started"), status.StartedAt));
                c.Facts.Add(new CheckFact(UiText.T("完了", "Completed"), status.CompletedAt));
                c.Facts.Add(new CheckFact(UiText.T("スクリプトのバージョン", "Script version"), status.ScriptVersion));
                if (Directory.Exists(PlatformScriptLogRoot))
                {
                    c.Facts.Add(new CheckFact(UiText.T("プラットフォームのログ", "Platform logs"), PlatformScriptLogRoot, true));
                }

                c.ItemsTitle = UiText.T("Install.ps1 の各手順", "Install.ps1 steps");
                foreach (var step in status.Steps ?? new List<SetupStep>())
                {
                    c.Items.Add(new CheckItem
                    {
                        Title = step.Name,
                        Subtitle = step.Detail,
                        Meta = step.Seconds.ToString("0.0", CultureInfo.InvariantCulture) + UiText.T(" 秒", " s"),
                        Badge = step.Status,
                    });
                }

                var tail = TailLines(SetupLogPath, 14);
                if (tail != null)
                {
                    c.ConsoleTitle = UiText.T("install.log (末尾)", "install.log (last lines)");
                    c.Console = tail;
                }

                if (!string.Equals(status.Result, "Succeeded", StringComparison.OrdinalIgnoreCase))
                {
                    c.Status = "warn";
                    c.Summary = UiText.IsEnglish
                        ? "The configuration script ran, but the result is " + status.Result + ". Check the list of steps."
                        : "構成スクリプトは実行されましたが、結果が " + status.Result + " です。手順の一覧を確認してください。";
                }
            });
        }

        private static string ReadLicense()
        {
            using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = hklm.OpenSubKey(ReportWriterCli.RegistryPath))
            {
                return key == null ? null : key.GetValue("LicenseKey") as string;
            }
        }

        private static string ServiceState(string name)
        {
            try
            {
                using (var service = new ServiceController(name))
                {
                    return service.DisplayName + ": " + service.Status;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                return UiText.T("取得できません (", "Unavailable (") + ex.Message + ")";
            }
        }

        private static string TailLines(string path, int count)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                var lines = reader.ReadToEnd().Replace("\r\n", "\n").Split('\n').Where(l => l.Trim().Length > 0).ToList();
                return string.Join(Environment.NewLine, lines.Skip(Math.Max(0, lines.Count - count)));
            }
        }

        private static string FormatInstallDate(string yyyymmdd)
        {
            DateTime date;
            return DateTime.TryParseExact(yyyymmdd, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
                ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : yyyymmdd;
        }

        private static string FormatBytes(long bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB", "PB" };
            double value = bytes;
            var unit = 0;
            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }

            return value.ToString(unit == 0 ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + units[unit];
        }

        private static string Truncate(string value, int max)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= max)
            {
                return value;
            }

            return value.Substring(0, max) + "…";
        }
    }
}
