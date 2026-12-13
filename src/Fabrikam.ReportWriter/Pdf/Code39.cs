using System;
using System.Collections.Generic;

namespace Fabrikam.ReportWriter.Pdf
{
    /// <summary>Code 39 のバー パターン。各文字は バー/スペース 交互の 9 要素で、'1' が太い要素。</summary>
    internal static class Code39
    {
        internal static readonly IDictionary<char, string> Patterns = new Dictionary<char, string>
        {
            ['0'] = "000110100", ['1'] = "100100001", ['2'] = "001100001", ['3'] = "101100000",
            ['4'] = "000110001", ['5'] = "100110000", ['6'] = "001110000", ['7'] = "000100101",
            ['8'] = "100100100", ['9'] = "001100100", ['A'] = "100001001", ['B'] = "001001001",
            ['C'] = "101001000", ['D'] = "000011001", ['E'] = "100011000", ['F'] = "001011000",
            ['G'] = "000001101", ['H'] = "100001100", ['I'] = "001001100", ['J'] = "000011100",
            ['K'] = "100000011", ['L'] = "001000011", ['M'] = "101000010", ['N'] = "000010011",
            ['O'] = "100010010", ['P'] = "001010010", ['Q'] = "000000111", ['R'] = "100000110",
            ['S'] = "001000110", ['T'] = "000010110", ['U'] = "110000001", ['V'] = "011000001",
            ['W'] = "111000000", ['X'] = "010010001", ['Y'] = "110010000", ['Z'] = "011010000",
            ['-'] = "010000101", ['.'] = "110000100", [' '] = "011000100", ['*'] = "010010100",
            ['$'] = "010101000", ['/'] = "010100010", ['+'] = "010001010", ['%'] = "000101010",
        };

        /// <summary>開始・終了文字 (*) を付けたバーの (x オフセット, 幅) の一覧を返す。</summary>
        internal static IList<Tuple<double, double>> Bars(string value, double narrow, double wide)
        {
            var bars = new List<Tuple<double, double>>();
            double x = 0;
            foreach (var c in "*" + value.ToUpperInvariant() + "*")
            {
                string pattern;
                if (!Patterns.TryGetValue(c, out pattern))
                {
                    throw new ArgumentException("Character '" + c + "' cannot be encoded in Code 39.", "value");
                }

                for (var i = 0; i < pattern.Length; i++)
                {
                    var w = pattern[i] == '1' ? wide : narrow;
                    if (i % 2 == 0)
                    {
                        bars.Add(Tuple.Create(x, w));
                    }

                    x += w;
                }

                x += narrow; // 文字間ギャップ
            }

            return bars;
        }

        internal static double Width(string value, double narrow, double wide)
        {
            var chars = value.Length + 2;
            return (chars * ((3 * wide) + (6 * narrow) + narrow)) - narrow;
        }
    }
}
