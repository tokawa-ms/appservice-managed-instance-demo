using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Fabrikam.ReportWriter.Pdf
{
    internal enum TextAlign
    {
        Left,
        Center,
        Right,
    }

    /// <summary>ページのコンテンツ ストリームを組み立てる。座標は PDF の単位 (pt、左下原点)。</summary>
    internal sealed class PdfCanvas
    {
        private const double Kappa = 0.5522847498;
        private readonly StringBuilder _sb = new StringBuilder();
        private double[] _fill = { 0, 0, 0 };

        public string FontResourceName { get; set; } = "F1";

        public byte[] ToBytes()
        {
            return Encoding.ASCII.GetBytes(_sb.ToString());
        }

        public void FillColor(double r, double g, double b)
        {
            _fill = new[] { r, g, b };
            Op("{0} {1} {2} rg", r, g, b);
        }

        public void StrokeColor(double r, double g, double b)
        {
            Op("{0} {1} {2} RG", r, g, b);
        }

        public void LineWidth(double width)
        {
            Op("{0} w", width);
        }

        public void FillRect(double x, double y, double w, double h)
        {
            Op("{0} {1} {2} {3} re f", x, y, w, h);
        }

        public void StrokeRect(double x, double y, double w, double h)
        {
            Op("{0} {1} {2} {3} re S", x, y, w, h);
        }

        public void Line(double x1, double y1, double x2, double y2)
        {
            Op("{0} {1} m {2} {3} l S", x1, y1, x2, y2);
        }

        public void StrokeCircle(double cx, double cy, double r)
        {
            var k = r * Kappa;
            Op("{0} {1} m", cx + r, cy);
            Op("{0} {1} {2} {3} {4} {5} c", cx + r, cy + k, cx + k, cy + r, cx, cy + r);
            Op("{0} {1} {2} {3} {4} {5} c", cx - k, cy + r, cx - r, cy + k, cx - r, cy);
            Op("{0} {1} {2} {3} {4} {5} c", cx - r, cy - k, cx - k, cy - r, cx, cy - r);
            Op("{0} {1} {2} {3} {4} {5} c", cx + k, cy - r, cx + r, cy - k, cx + r, cy);
            _sb.Append("S\n");
        }

        public void Text(double x, double y, double size, string text, TextAlign align = TextAlign.Left, bool bold = false)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            var width = Measure(text, size);
            var left = align == TextAlign.Left ? x : align == TextAlign.Center ? x - (width / 2) : x - width;

            _sb.Append("q\n");
            if (bold)
            {
                // 疑似ボールド: 塗りと同じ色の輪郭を重ねて描画する
                Op("2 Tr {0} w {1} {2} {3} RG", size * 0.028, _fill[0], _fill[1], _fill[2]);
            }

            Op("BT /{0} {1} Tf {2} {3} Td", FontResourceName, size, left, y);
            _sb.Append(EncodeUcs2(text)).Append(" Tj ET\nQ\n");
        }

        /// <summary>CID フォントの幅 (/DW 1000, 半角 CID 231-325 と半角カナは 500) で文字列幅を見積もる。</summary>
        public static double Measure(string text, double size)
        {
            double units = 0;
            foreach (var c in text ?? string.Empty)
            {
                units += IsHalfWidth(c) ? 500 : 1000;
            }

            return units * size / 1000.0;
        }

        public static IList<string> Wrap(string text, double size, double maxWidth)
        {
            var lines = new List<string>();
            foreach (var paragraph in (text ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
            {
                var current = new StringBuilder();
                double width = 0;
                foreach (var c in paragraph)
                {
                    var w = (IsHalfWidth(c) ? 500 : 1000) * size / 1000.0;
                    if (width + w > maxWidth && current.Length > 0)
                    {
                        lines.Add(current.ToString());
                        current.Clear();
                        width = 0;
                    }

                    current.Append(c);
                    width += w;
                }

                lines.Add(current.ToString());
            }

            return lines;
        }

        internal static bool IsHalfWidth(char c)
        {
            return (c >= 0x20 && c <= 0x7E) || (c >= 0xFF61 && c <= 0xFF9F);
        }

        internal static string EncodeUcs2(string text)
        {
            var sb = new StringBuilder("<");
            foreach (var c in text)
            {
                // サロゲート ペアは UCS-2 の CMap では扱えないため〓に置き換える
                var code = char.IsSurrogate(c) ? 0x3013 : c;
                sb.Append(code.ToString("X4", CultureInfo.InvariantCulture));
            }

            return sb.Append('>').ToString();
        }

        private void Op(string format, params object[] args)
        {
            var formatted = new object[args.Length];
            for (var i = 0; i < args.Length; i++)
            {
                formatted[i] = args[i] is double ? Num((double)args[i]) : args[i];
            }

            _sb.AppendFormat(CultureInfo.InvariantCulture, format, formatted).Append('\n');
        }

        private static string Num(double value)
        {
            return Math.Round(value, 3).ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
