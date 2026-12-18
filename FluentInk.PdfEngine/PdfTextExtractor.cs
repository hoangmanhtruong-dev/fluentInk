using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Pdf.IO;

namespace FluentInk.PdfEngine;

public static partial class PdfTextExtractor
{
    public static string[] ExtractAllPageTexts(string pdfPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(pdfPath) || !File.Exists(pdfPath))
            return [];

        try
        {
            using var document = PdfReader.Open(pdfPath, PdfDocumentOpenMode.Import);
            var texts = new string[document.PageCount];
            for (int i = 0; i < document.PageCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                texts[i] = ExtractPageTextSafe(document.Pages[i]);
            }
            return texts;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return [];
        }
    }

    private sealed class FontCMap
    {
        public Dictionary<int, string> Map { get; } = [];
        public bool SingleByte { get; set; }
    }

    private static string ExtractPageTextSafe(PdfPage page)
    {
        try
        {
            var sb = new StringBuilder();
            var resources = page.Elements.GetDictionary("/Resources");
            var fontMaps = LoadFontMaps(resources);
            var xObjects = resources?.Elements.GetDictionary("/XObject");
            var content = ContentReader.ReadContent(page);
            string activeFont = "";
            double activeFontSize = 12;
            ExtractFromSequence(content, fontMaps, xObjects, ref activeFont, ref activeFontSize, sb, depth: 0);
            return NormalizeWhitespace(sb.ToString());
        }
        catch
        {
            return string.Empty;
        }
    }

    private static Dictionary<string, FontCMap> LoadFontMaps(PdfDictionary? resources)
    {
        var result = new Dictionary<string, FontCMap>(StringComparer.Ordinal);
        var fonts = resources?.Elements.GetDictionary("/Font");
        if (fonts == null)
            return result;

        foreach (var key in fonts.Elements.Keys)
        {
            try
            {
                var fontDict = ResolveDict(fonts.Elements[key]);
                var toUni = ResolveDict(fontDict?.Elements["/ToUnicode"]);
                var rawBytes = toUni?.Stream?.Value;
                if (rawBytes is { Length: > 0 })
                {
                    if (toUni?.Stream != null && TryUnfilterStream(toUni, out var decodedBytes))
                        rawBytes = decodedBytes;
                    var cmapText = Encoding.Latin1.GetString(rawBytes);
                    var cmap = ParseToUnicodeCMap(cmapText);
                    if (cmap.Map.Count > 0)
                        result[key] = cmap;
                }
            }
            catch { }
        }
        return result;
    }

    private static bool TryUnfilterStream(PdfDictionary streamDict, out byte[] decoded)
    {
        try
        {
            decoded = streamDict.Stream.UnfilteredValue;
            return decoded is { Length: > 0 };
        }
        catch
        {
            decoded = [];
            return false;
        }
    }

    private static PdfDictionary? ResolveDict(PdfItem? item) => item switch
    {
        PdfReference rf => rf.Value as PdfDictionary,
        PdfDictionary dict => dict,
        _ => null,
    };

    private static void ExtractFromSequence(
        CObject obj,
        Dictionary<string, FontCMap> fontMaps,
        PdfDictionary? xObjects,
        ref string activeFont,
        ref double activeFontSize,
        StringBuilder sb,
        int depth
    )
    {
        if (depth > 8)
            return;

        switch (obj)
        {
            case CArray arr:
                fontMaps.TryGetValue(activeFont, out var arrMap);
                foreach (var element in arr)
                {
                    if (element is CString str)
                        AppendDecodedPdfString(str, arrMap, sb);
                    else if (element is CNumber num && TryGetNumericOffset(num) < -180)
                        AppendWordSpace(sb);
                }
                break;

            case CSequence seq:
                foreach (var child in seq)
                    ExtractFromSequence(child, fontMaps, xObjects, ref activeFont, ref activeFontSize, sb, depth);
                break;

            case COperator op:
                var name = op.OpCode.Name;
                if (name == "Tf" && op.Operands.Count >= 1 && op.Operands[0] is CName fontName)
                {
                    activeFont = fontName.Name;
                    if (op.Operands.Count >= 2 && op.Operands[1] is CNumber szNum)
                    {
                        double sz = Math.Abs(TryGetNumericOffset(szNum));
                        if (double.IsFinite(sz) && sz > 0.5)
                            activeFontSize = sz;
                    }
                }
                else if (name is "Tj" or "TJ")
                {
                    fontMaps.TryGetValue(activeFont, out var opMap);
                    foreach (var operand in op.Operands)
                    {
                        if (operand is CString cs)
                            AppendDecodedPdfString(cs, opMap, sb);
                        else if (operand is CArray ca)
                            ExtractFromSequence(ca, fontMaps, xObjects, ref activeFont, ref activeFontSize, sb, depth);
                    }
                }
                else if (name is "'" or "\"")
                {
                    AppendWordSpace(sb);
                    fontMaps.TryGetValue(activeFont, out var qMap);
                    foreach (var operand in op.Operands)
                    {
                        if (operand is CString cs)
                            AppendDecodedPdfString(cs, qMap, sb);
                    }
                    AppendWordSpace(sb);
                }
                else if (name is "Td" or "TD")
                {
                    double dx = op.Operands.Count >= 1 && op.Operands[0] is CNumber n0 ? TryGetNumericOffset(n0) : 0;
                    double dy = op.Operands.Count >= 2 && op.Operands[1] is CNumber n1 ? TryGetNumericOffset(n1) : 0;
                    if (Math.Abs(dy) > activeFontSize * 0.35
                        || dx < -activeFontSize * 0.5
                        || dx > activeFontSize * 1.15)
                    {
                        AppendWordSpace(sb);
                    }
                }
                else if (name is "Tm" or "T*" or "ET")
                {
                    AppendWordSpace(sb);
                }
                else if (name == "Do" && op.Operands.Count >= 1 && op.Operands[0] is CName xName && xObjects != null)
                {
                    var xObj = ResolveDict(xObjects.Elements[xName.Name]);
                    if (xObj != null && xObj.Elements.GetName("/Subtype") == "/Form")
                    {
                        try
                        {
                            var subBytes = xObj.Stream?.UnfilteredValue;
                            if (subBytes is { Length: > 0 })
                            {
                                var subRes = xObj.Elements.GetDictionary("/Resources");
                                var subFonts = subRes != null ? LoadFontMaps(subRes) : fontMaps;
                                var subXObj = subRes?.Elements.GetDictionary("/XObject") ?? xObjects;
                                var subContent = ContentReader.ReadContent(subBytes);
                                string subFont = activeFont;
                                double subSize = activeFontSize;
                                ExtractFromSequence(subContent, subFonts, subXObj, ref subFont, ref subSize, sb, depth + 1);
                            }
                        }
                        catch { }
                    }
                }
                break;

            case CString cstr:
                fontMaps.TryGetValue(activeFont, out var cMap);
                AppendDecodedPdfString(cstr, cMap, sb);
                break;
        }
    }

    private static void AppendWordSpace(StringBuilder sb)
    {
        if (sb.Length > 0 && sb[^1] != '\n' && sb[^1] != ' ')
            sb.Append(' ');
    }

    private static double TryGetNumericOffset(CNumber num) => num switch
    {
        CInteger ci => ci.Value,
        CReal cr => cr.Value,
        _ => 0,
    };

    private static void AppendDecodedPdfString(CString cstr, FontCMap? cmap, StringBuilder sb)
    {
        var value = cstr.Value;
        if (string.IsNullOrEmpty(value))
            return;

        if (cmap != null && cmap.Map.Count > 0)
        {
            if (cmap.SingleByte)
            {
                foreach (char ch in value)
                {
                    if (cmap.Map.TryGetValue(ch & 0xFF, out var mapped))
                        sb.Append(mapped);
                }
                return;
            }
            if (value.Length >= 2 && value.Length % 2 == 0)
            {
                bool anyMatched = false;
                var decoded = new StringBuilder(value.Length / 2);
                for (int i = 0; i + 1 < value.Length; i += 2)
                {
                    int gid = ((value[i] & 0xFF) << 8) | (value[i + 1] & 0xFF);
                    if (cmap.Map.TryGetValue(gid, out var mapped))
                    {
                        decoded.Append(mapped);
                        anyMatched = true;
                    }
                }
                if (anyMatched)
                {
                    sb.Append(decoded);
                    return;
                }
            }
        }

        if (value.Length >= 2 && value[0] == '\u00FE' && value[1] == '\u00FF' && value.Length % 2 == 0)
        {
            for (int i = 2; i + 1 < value.Length; i += 2)
            {
                char ch = (char)((value[i] << 8) | value[i + 1]);
                if (!char.IsControl(ch) || ch is '\n' or '\r' or '\t')
                    sb.Append(ch);
            }
            return;
        }

        foreach (char ch in value)
        {
            if (ch == '\0')
                continue;
            if (!char.IsControl(ch) || ch is '\n' or '\r' or '\t')
                sb.Append(ch);
        }
    }

    private static readonly Regex BfCharSectionRegex = new(
        @"beginbfchar([\s\S]*?)endbfchar",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250)
    );

    private static readonly Regex BfRangeSectionRegex = new(
        @"beginbfrange([\s\S]*?)endbfrange",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250)
    );

    private static readonly Regex HexTokenRegex = new(
        @"<([0-9A-Fa-f]+)>",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250)
    );

    private static FontCMap ParseToUnicodeCMap(string text)
    {
        var cmap = new FontCMap();
        bool sawSingle = false, sawMulti = false;

        foreach (Match sec in BfCharSectionRegex.Matches(text))
        {
            var tokens = HexTokenRegex.Matches(sec.Groups[1].Value);
            for (int i = 0; i + 1 < tokens.Count; i += 2)
            {
                string srcHex = tokens[i].Groups[1].Value;
                string dstHex = tokens[i + 1].Groups[1].Value;
                if (int.TryParse(srcHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                {
                    if (srcHex.Length <= 2) sawSingle = true; else sawMulti = true;
                    cmap.Map[code] = DecodeUtf16Hex(dstHex);
                }
            }
        }

        foreach (Match sec in BfRangeSectionRegex.Matches(text))
        {
            var line = sec.Groups[1].Value;
            var matches = Regex.Matches(line, @"<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>");
            foreach (Match rm in matches)
            {
                string sHex = rm.Groups[1].Value;
                string eHex = rm.Groups[2].Value;
                string dHex = rm.Groups[3].Value;
                if (int.TryParse(sHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int start)
                    && int.TryParse(eHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int end)
                    && int.TryParse(dHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int dstStart)
                    && end >= start && end - start <= 2048)
                {
                    if (sHex.Length <= 2) sawSingle = true; else sawMulti = true;
                    for (int c = start; c <= end; c++)
                        cmap.Map[c] = char.ConvertFromUtf32(dstStart + (c - start));
                }
            }
        }

        cmap.SingleByte = sawSingle && !sawMulti;
        return cmap;
    }

    private static string DecodeUtf16Hex(string hex)
    {
        if (hex.Length == 0)
            return "";
        if (hex.Length % 4 != 0)
            hex = hex.PadLeft(((hex.Length + 3) / 4) * 4, '0');
        var sb = new StringBuilder(hex.Length / 4);
        for (int i = 0; i + 3 < hex.Length; i += 4)
        {
            if (ushort.TryParse(hex.AsSpan(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort u))
                sb.Append((char)u);
        }
        return sb.ToString();
    }

    private static string NormalizeWhitespace(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return string.Empty;
        var sb = new StringBuilder(input.Length);
        bool prevSpace = true;
        foreach (char ch in input.Normalize(NormalizationForm.FormC))
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                prevSpace = false;
            }
        }
        return sb.ToString().Trim();
    }
}
