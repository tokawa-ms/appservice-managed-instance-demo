using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Fabrikam.ReportWriter.Pdf
{
    /// <summary>
    /// 1 ページの PDF 1.4 を組み立てる最小限のライター。
    /// 日本語は埋め込みなしの CID フォント (Adobe-Japan1 / UniJIS-UCS2-HW-H) で出力し、表示側のフォントで描画させる。
    /// </summary>
    internal sealed class PdfBuilder
    {
        private readonly List<byte[]> _objects = new List<byte[]>();

        public int Reserve()
        {
            _objects.Add(null);
            return _objects.Count;
        }

        public void Set(int objectNumber, string body)
        {
            _objects[objectNumber - 1] = Encoding.ASCII.GetBytes(body);
        }

        public void SetStream(int objectNumber, byte[] data)
        {
            var head = Encoding.ASCII.GetBytes("<< /Length " + data.Length.ToString(CultureInfo.InvariantCulture) + " >>\nstream\n");
            var tail = Encoding.ASCII.GetBytes("\nendstream");
            var body = new byte[head.Length + data.Length + tail.Length];
            Buffer.BlockCopy(head, 0, body, 0, head.Length);
            Buffer.BlockCopy(data, 0, body, head.Length, data.Length);
            Buffer.BlockCopy(tail, 0, body, head.Length + data.Length, tail.Length);
            _objects[objectNumber - 1] = body;
        }

        public byte[] Build(int catalogObject, int infoObject)
        {
            using (var stream = new MemoryStream())
            {
                Write(stream, "%PDF-1.4\n");
                stream.Write(new byte[] { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A }, 0, 6);

                var offsets = new long[_objects.Count];
                for (var i = 0; i < _objects.Count; i++)
                {
                    if (_objects[i] == null)
                    {
                        throw new InvalidOperationException("PDF object " + (i + 1) + " was reserved but never written.");
                    }

                    offsets[i] = stream.Position;
                    Write(stream, (i + 1).ToString(CultureInfo.InvariantCulture) + " 0 obj\n");
                    stream.Write(_objects[i], 0, _objects[i].Length);
                    Write(stream, "\nendobj\n");
                }

                var xref = stream.Position;
                var sb = new StringBuilder();
                sb.Append("xref\n0 ").Append(_objects.Count + 1).Append('\n');
                sb.Append("0000000000 65535 f \n");
                foreach (var offset in offsets)
                {
                    sb.Append(offset.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
                }

                sb.Append("trailer\n<< /Size ").Append(_objects.Count + 1)
                  .Append(" /Root ").Append(catalogObject).Append(" 0 R")
                  .Append(" /Info ").Append(infoObject).Append(" 0 R >>\n")
                  .Append("startxref\n").Append(xref.ToString(CultureInfo.InvariantCulture)).Append("\n%%EOF\n");
                Write(stream, sb.ToString());
                return stream.ToArray();
            }
        }

        /// <summary>文字列を UTF-16BE (BOM 付き) の16進文字列にする。/Info などのテキスト文字列用。</summary>
        public static string TextString(string value)
        {
            var sb = new StringBuilder("<FEFF");
            foreach (var c in value ?? string.Empty)
            {
                sb.Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            }

            return sb.Append('>').ToString();
        }

        private static void Write(Stream stream, string text)
        {
            var bytes = Encoding.ASCII.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
        }
    }
}
