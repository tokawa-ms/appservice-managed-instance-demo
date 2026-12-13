using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace ContosoInvoice.Web.Legacy
{
    public sealed class ReportWriterInstallation
    {
        public string InstallDir { get; set; }
        public string ExePath { get; set; }
        public string Version { get; set; }
        public string Edition { get; set; }
    }

    public sealed class MsiProductInfo
    {
        public string ProductCode { get; set; }
        public string DisplayName { get; set; }
        public string DisplayVersion { get; set; }
        public string Publisher { get; set; }
        public string InstallDate { get; set; }
    }

    public sealed class CliRunResult
    {
        public string CommandLine { get; set; }
        public int ExitCode { get; set; }
        public string StandardOutput { get; set; }
        public string StandardError { get; set; }
        public long ElapsedMs { get; set; }
    }

    [Serializable]
    public sealed class ExternalToolException : Exception
    {
        public ExternalToolException(string message, int exitCode)
            : base(message)
        {
            ExitCode = exitCode;
        }

        public int ExitCode { get; private set; }
    }

    /// <summary>
    /// 帳票出力は他社製の Fabrikam ReportWriter (コマンドライン版) に任せている。
    /// ベンダーからは MSI でのみ提供され、インストール先はレジストリから取得する決まり。
    /// </summary>
    public static class ReportWriterCli
    {
        public const string RegistryPath = @"SOFTWARE\Fabrikam\ReportWriter";
        public const string ProductName = "Fabrikam ReportWriter CLI";
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

        public static ReportWriterInstallation Locate()
        {
            using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = hklm.OpenSubKey(RegistryPath))
            {
                if (key == null)
                {
                    throw new LegacyDependencyException(UiText.IsEnglish
                        ? @"HKLM\" + RegistryPath + " does not exist. " + ProductName + " (MSI) is not installed."
                        : @"HKLM\" + RegistryPath + " が存在しません。" + ProductName + " (MSI) がインストールされていません。");
                }

                var installDir = key.GetValue("InstallDir") as string;
                if (string.IsNullOrEmpty(installDir))
                {
                    throw new LegacyDependencyException(@"HKLM\" + RegistryPath + UiText.T(@"\InstallDir が設定されていません。", @"\InstallDir is not set."));
                }

                var exe = Path.Combine(installDir, "frwcli.exe");
                if (!File.Exists(exe))
                {
                    throw new FileNotFoundException(UiText.T("frwcli.exe が見つかりません。", "frwcli.exe was not found."), exe);
                }

                return new ReportWriterInstallation
                {
                    InstallDir = installDir,
                    ExePath = exe,
                    Version = key.GetValue("Version") as string,
                    Edition = key.GetValue("Edition") as string,
                };
            }
        }

        /// <summary>Windows Installer の登録 (プログラムと機能) から製品情報を探す。</summary>
        public static MsiProductInfo FindMsiRegistration()
        {
            using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var uninstall = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
            {
                if (uninstall == null)
                {
                    return null;
                }

                foreach (var name in uninstall.GetSubKeyNames())
                {
                    using (var product = uninstall.OpenSubKey(name))
                    {
                        if (product != null && string.Equals(product.GetValue("DisplayName") as string, ProductName, StringComparison.Ordinal))
                        {
                            return new MsiProductInfo
                            {
                                ProductCode = name,
                                DisplayName = ProductName,
                                DisplayVersion = product.GetValue("DisplayVersion") as string,
                                Publisher = product.GetValue("Publisher") as string,
                                InstallDate = product.GetValue("InstallDate") as string,
                            };
                        }
                    }
                }
            }

            return null;
        }

        public static CliRunResult Run(ReportWriterInstallation installation, string arguments)
        {
            var startInfo = new ProcessStartInfo(installation.ExePath, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = installation.InstallDir,
            };

            var stopwatch = Stopwatch.StartNew();
            using (var process = Process.Start(startInfo))
            {
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit((int)Timeout.TotalMilliseconds))
                {
                    try
                    {
                        process.Kill();
                    }
                    catch (InvalidOperationException)
                    {
                    }

                    throw new TimeoutException(UiText.IsEnglish
                        ? "frwcli.exe did not exit within " + Timeout.TotalSeconds + " seconds."
                        : "frwcli.exe が " + Timeout.TotalSeconds + " 秒以内に終了しませんでした。");
                }

                process.WaitForExit();
                return new CliRunResult
                {
                    CommandLine = "frwcli " + arguments,
                    ExitCode = process.ExitCode,
                    StandardOutput = stdout.Result.TrimEnd(),
                    StandardError = stderr.Result.TrimEnd(),
                    ElapsedMs = stopwatch.ElapsedMilliseconds,
                };
            }
        }

        /// <summary>帳票データを JSON にして frwcli render を実行し、PDF を出力する。</summary>
        public static CliRunResult RenderInvoice(ReportDocument document, string outputPath)
        {
            var installation = Locate();
            var input = Path.Combine(Path.GetTempPath(), "frw-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(input, new JavaScriptSerializer().Serialize(document), new UTF8Encoding(false));
            try
            {
                var result = Run(installation, "render --template " + UiText.InvoiceTemplate + " --input \"" + input + "\" --output \"" + outputPath + "\"");
                if (result.ExitCode != 0)
                {
                    throw new ExternalToolException(
                        (UiText.IsEnglish
                            ? "frwcli.exe failed with exit code " + result.ExitCode + ": "
                            : "frwcli.exe が終了コード " + result.ExitCode + " で失敗しました: ") + (string.IsNullOrEmpty(result.StandardError) ? result.StandardOutput : result.StandardError),
                        result.ExitCode);
                }

                return result;
            }
            finally
            {
                File.Delete(input);
            }
        }
    }
}
