using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Fabrikam.ReportWriter
{
    internal static class Program
    {
        internal const string ProductName = "Fabrikam ReportWriter CLI";
        internal const string ProductVersion = "3.3.0";

        private const int ExitOk = 0;
        private const int ExitUsage = 2;
        private const int ExitLicense = 3;
        private const int ExitInput = 4;
        private const int ExitOutput = 5;

        private static int Main(string[] args)
        {
            // CreateNoWindow で起動されるとコンソールが無いため、Console.OutputEncoding は使わずにストリームを差し替える。
            var utf8 = new UTF8Encoding(false);
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true });
            Console.SetError(new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true });

            if (args.Length == 0 || args[0] == "-h" || args[0] == "--help" || args[0] == "help")
            {
                PrintUsage();
                return args.Length == 0 ? ExitUsage : ExitOk;
            }

            if (args[0] == "--version" || args[0] == "version")
            {
                return PrintVersion();
            }

            if (args[0] == "render")
            {
                return Render(args);
            }

            Console.Error.WriteLine("FRW-E000: Unknown command '{0}'.", args[0]);
            PrintUsage();
            return ExitUsage;
        }

        private static int PrintVersion()
        {
            Console.WriteLine("{0} {1}", ProductName, ProductVersion);
            Console.WriteLine("Copyright (c) Fabrikam, Inc. All rights reserved.");
            Console.WriteLine("Runtime     : .NET Framework CLR {0} ({1})", Environment.Version, Environment.Is64BitProcess ? "64-bit" : "32-bit");
            Console.WriteLine("Install dir : {0}", AppDomain.CurrentDomain.BaseDirectory);

            var key = LicenseManager.ReadLicenseKey();
            Console.WriteLine("License     : {0}", key == null ? "not installed" : LicenseManager.Mask(key));
            return ExitOk;
        }

        private static int Render(string[] args)
        {
            var options = ParseOptions(args, 1);
            string input;
            string output;
            string template;
            options.TryGetValue("--input", out input);
            options.TryGetValue("--output", out output);
            if (!options.TryGetValue("--template", out template))
            {
                template = InvoiceRenderer.TemplateJapanese;
            }

            if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(output))
            {
                Console.Error.WriteLine("FRW-E002: --input and --output are required.");
                return ExitUsage;
            }

            if (!InvoiceRenderer.IsKnownTemplate(template))
            {
                Console.Error.WriteLine("FRW-E003: Template '{0}' is not installed. Available templates: {1}, {2}", template, InvoiceRenderer.TemplateJapanese, InvoiceRenderer.TemplateEnglish);
                return ExitUsage;
            }

            template = template.ToLowerInvariant();

            var licenseKey = LicenseManager.ReadLicenseKey();
            if (licenseKey == null)
            {
                Console.Error.WriteLine(@"FRW-E001: License key not found. Expected REG_SZ value HKLM\{0}\{1}.", LicenseManager.RegistryPath, LicenseManager.ValueName);
                return ExitLicense;
            }

            if (!LicenseManager.IsValidFormat(licenseKey))
            {
                Console.Error.WriteLine("FRW-E004: License key has an invalid format.");
                return ExitLicense;
            }

            InvoiceDocument document;
            try
            {
                var json = File.ReadAllText(input, Encoding.UTF8);
                document = new JavaScriptSerializer().Deserialize<InvoiceDocument>(json);
                Validate(document, template);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("FRW-E010: Failed to read input '{0}': {1}", input, ex.Message);
                return ExitInput;
            }

            byte[] pdf;
            try
            {
                var renderer = new InvoiceRenderer(new RenderContext
                {
                    HostName = Environment.MachineName,
                    MaskedLicense = LicenseManager.Mask(licenseKey),
                    GeneratedAt = DateTimeOffset.Now,
                    Template = template,
                });
                pdf = renderer.Render(document);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("FRW-E020: Rendering failed: {0}", ex.Message);
                return ExitOutput;
            }

            try
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(output));
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllBytes(output, pdf);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("FRW-E030: Failed to write output '{0}': {1}", output, ex.Message);
                return ExitOutput;
            }

            Console.WriteLine("OK: template={0} pages=1 bytes={1} output={2}", template, pdf.Length, output);
            return ExitOk;
        }

        private static void Validate(InvoiceDocument document, string template)
        {
            if (document == null)
            {
                throw new InvalidDataException("Input is empty.");
            }

            if (string.IsNullOrWhiteSpace(document.InvoiceNumber))
            {
                throw new InvalidDataException("InvoiceNumber is required.");
            }

            if (document.Lines == null || document.Lines.Count == 0)
            {
                throw new InvalidDataException("At least one line is required.");
            }

            if (document.Lines.Count > InvoiceRenderer.MaxLines)
            {
                throw new InvalidDataException("The " + template + " template supports up to " + InvoiceRenderer.MaxLines + " lines.");
            }
        }

        private static Dictionary<string, string> ParseOptions(string[] args, int start)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = start; i < args.Length; i++)
            {
                if (args[i].StartsWith("--", StringComparison.Ordinal) && i + 1 < args.Length)
                {
                    result[args[i]] = args[i + 1];
                    i++;
                }
            }

            return result;
        }

        private static void PrintUsage()
        {
            Console.WriteLine("{0} {1}", ProductName, ProductVersion);
            Console.WriteLine();
            Console.WriteLine("Usage:");
            Console.WriteLine("  frwcli --version");
            Console.WriteLine("  frwcli render --input <invoice.json> --output <invoice.pdf> [--template invoice-jp|invoice-en]");
            Console.WriteLine();
            Console.WriteLine("Exit codes: 0=OK, 2=usage, 3=license, 4=input, 5=output");
        }
    }
}
