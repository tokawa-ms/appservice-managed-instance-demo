using System;
using System.Collections.Generic;
using System.Configuration;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ContosoInvoice.Web.Legacy
{
    public sealed class DriveSnapshot
    {
        public string Name { get; set; }
        public string DriveType { get; set; }
        public string Format { get; set; }
        public long TotalBytes { get; set; }
        public long FreeBytes { get; set; }
    }

    public sealed class HeartbeatInfo
    {
        public string Host { get; set; }
        public DateTime LastWriteTime { get; set; }
    }

    /// <summary>
    /// 発行した請求書は、ファイル サーバーを Z: にマップした共有フォルダーへ保存する。
    /// 経理部門は同じ共有をエクスプローラーで開いて PDF を確認している。
    /// </summary>
    public sealed class InvoiceShare
    {
        private static readonly Regex MonthPattern = new Regex(@"^\d{4}-\d{2}$", RegexOptions.CultureInvariant);
        private static readonly Regex FilePattern = new Regex(@"^INV-\d{6}-\d{6}[0-9A-Z]{2}\.pdf$", RegexOptions.CultureInvariant);

        public InvoiceShare()
            : this(ConfigurationManager.AppSettings["Invoice:ShareRoot"] ?? @"Z:\Invoices")
        {
        }

        public InvoiceShare(string root)
        {
            Root = root;
        }

        public string Root { get; private set; }

        public string DriveRoot
        {
            get { return Path.GetPathRoot(Root); }
        }

        public static bool IsValidMonth(string month)
        {
            return month != null && MonthPattern.IsMatch(month);
        }

        public static bool IsValidPdfFileName(string fileName)
        {
            return fileName != null && FilePattern.IsMatch(fileName);
        }

        public InvoiceRecord Save(string sourcePdf, InvoiceRecord record)
        {
            var folder = Path.Combine(Root, record.Month);
            Directory.CreateDirectory(folder);
            File.Copy(sourcePdf, Path.Combine(folder, record.PdfFileName), false);
            var json = new JavaScriptSerializer().Serialize(record);
            File.WriteAllText(Path.Combine(folder, Path.ChangeExtension(record.PdfFileName, ".json")), json, new UTF8Encoding(false));
            return record;
        }

        public IList<InvoiceRecord> ListRecent(int max)
        {
            if (!Directory.Exists(Root))
            {
                // 発行時と同じく保存先フォルダーを用意する。Z: が無い環境ではここで OS の例外になる
                Directory.CreateDirectory(Root);
                return new List<InvoiceRecord>();
            }

            var serializer = new JavaScriptSerializer();
            var months = Directory.GetDirectories(Root)
                .Select(Path.GetFileName)
                .Where(IsValidMonth)
                .OrderByDescending(m => m, StringComparer.Ordinal)
                .Take(3);

            var records = new List<InvoiceRecord>();
            foreach (var month in months)
            {
                foreach (var file in Directory.GetFiles(Path.Combine(Root, month), "INV-*.json"))
                {
                    try
                    {
                        records.Add(serializer.Deserialize<InvoiceRecord>(File.ReadAllText(file, Encoding.UTF8)));
                    }
                    catch (ArgumentException)
                    {
                        // 壊れた記録ファイルは一覧に出さない
                    }
                }
            }

            return records
                .OrderByDescending(r => r.IssuedAt, StringComparer.Ordinal)
                .Take(max)
                .ToList();
        }

        public int CountInvoices()
        {
            return Directory.Exists(Root) ? Directory.GetFiles(Root, "INV-*.pdf", SearchOption.AllDirectories).Length : 0;
        }

        /// <summary>検証済みの年月とファイル名から PDF のフル パスを返す。不正な値なら null。</summary>
        public string ResolvePdf(string month, string fileName)
        {
            if (!IsValidMonth(month) || !IsValidPdfFileName(fileName))
            {
                return null;
            }

            return Path.Combine(Root, month, fileName);
        }

        /// <summary>共有上にインスタンスごとのハートビート ファイルを書き、全インスタンス分を読み返す。</summary>
        public IList<HeartbeatInfo> WriteHeartbeat()
        {
            var folder = Path.Combine(DriveRoot, "_heartbeat");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, Environment.MachineName + ".txt");
            File.WriteAllText(path, DateTime.Now.ToString("o", CultureInfo.InvariantCulture) + Environment.NewLine + Environment.MachineName, Encoding.UTF8);
            var check = File.ReadAllText(path, Encoding.UTF8);
            if (check.IndexOf(Environment.MachineName, StringComparison.Ordinal) < 0)
            {
                throw new IOException(UiText.T("書き込んだ内容を読み戻せませんでした: ", "Could not read back the written content: ") + path);
            }

            return new DirectoryInfo(folder).GetFiles("*.txt")
                .OrderByDescending(f => f.LastWriteTime)
                .Select(f => new HeartbeatInfo { Host = Path.GetFileNameWithoutExtension(f.Name), LastWriteTime = f.LastWriteTime })
                .ToList();
        }

        public DriveSnapshot DescribeDrive()
        {
            var drive = new DriveInfo(DriveRoot);
            var snapshot = new DriveSnapshot { Name = drive.Name, DriveType = drive.DriveType.ToString() };
            if (drive.IsReady)
            {
                snapshot.Format = drive.DriveFormat;
                snapshot.TotalBytes = drive.TotalSize;
                snapshot.FreeBytes = drive.AvailableFreeSpace;
            }

            return snapshot;
        }
    }
}
