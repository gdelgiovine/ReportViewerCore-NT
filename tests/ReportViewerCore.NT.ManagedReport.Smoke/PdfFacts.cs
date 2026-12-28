using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

// Dependency-free inspection of the PDFs produced by the smoke tests, so the managed NT
// path can be checked on Windows without external PDF tools.
sealed partial class PdfFacts
{
    public int Pages { get; private init; }
    public int Fonts { get; private init; }
    public int EmbeddedFonts { get; private init; }
    public int SubsetFonts { get; private init; }
    public int ToUnicodeMaps { get; private init; }
    public int Images { get; private init; }
    public int AlphaImages { get; private init; }
    public int TextShows { get; private init; }
    public int Rectangles { get; private init; }
    public int PathSegments { get; private init; }
    public int ImageDraws { get; private init; }

    public static PdfFacts Read(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        int textShows = 0, rectangles = 0, pathSegments = 0, imageDraws = 0;
        foreach (Match stream in StreamObject().Matches(text))
        {
            string dict = stream.Groups["dict"].Value;
            if (!dict.Contains("/FlateDecode", StringComparison.Ordinal) ||
                dict.Contains("/Subtype /Image", StringComparison.Ordinal) ||
                dict.Contains("/Length1", StringComparison.Ordinal) ||
                !int.TryParse(Length().Match(dict).Groups[1].Value, out int length))
                continue;
            int start = stream.Index + stream.Length;
            if (length <= 0 || start + length > pdf.Length) continue;
            if (!TryInflate(pdf.AsSpan(start, length), out string content)) continue;
            textShows += Count(content, TextShow());
            rectangles += Count(content, Rectangle());
            pathSegments += Count(content, PathSegment());
            imageDraws += Count(content, ImageDraw());
        }
        return new PdfFacts
        {
            Pages = CountPages(text),
            Fonts = Count(text, BaseFont()),
            EmbeddedFonts = Count(text, EmbeddedFontFile()),
            SubsetFonts = Count(text, SubsetBaseFont()),
            ToUnicodeMaps = Count(text, ToUnicode()),
            Images = Count(text, ImageXObject()),
            AlphaImages = Count(text, SoftMask()),
            TextShows = textShows,
            Rectangles = rectangles,
            PathSegments = pathSegments,
            ImageDraws = imageDraws,
        };
    }

    public override string ToString() =>
        $"pages={Pages} fonts={Fonts} embeddedFonts={EmbeddedFonts} subsetFonts={SubsetFonts} toUnicode={ToUnicodeMaps} " +
        $"images={Images} alphaImages={AlphaImages} imageDraws={ImageDraws} textShows={TextShows} " +
        $"rectangles={Rectangles} pathSegments={PathSegments}";

    private static int Count(string text, Regex regex) => regex.Matches(text).Count;

    // Incremental updates repeat objects (a rewritten page appears twice), so count distinct page object numbers.
    private static int CountPages(string text)
    {
        var ids = new HashSet<int>();
        var headers = ObjectHeader().Matches(text);
        for (int i = 0; i < headers.Count; i++)
        {
            int start = headers[i].Index + headers[i].Length;
            int end = i + 1 < headers.Count ? headers[i + 1].Index : text.Length;
            if (end <= start || !Page().IsMatch(text.AsSpan(start, end - start)))
                continue;
            ids.Add(int.Parse(headers[i].Groups["num"].Value, CultureInfo.InvariantCulture));
        }
        return ids.Count;
    }

    private static bool TryInflate(ReadOnlySpan<byte> data, out string content)
    {
        try
        {
            using var input = new MemoryStream(data.ToArray());
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            using var reader = new StreamReader(zlib, Encoding.Latin1);
            content = reader.ReadToEnd();
            return true;
        }
        catch (InvalidDataException)
        {
            content = string.Empty;
            return false;
        }
    }

    [GeneratedRegex(@"/Type\s*/Page(?!s)")] private static partial Regex Page();
    [GeneratedRegex(@"(?m)^(?<num>\d+)\s+0\s+obj\b")] private static partial Regex ObjectHeader();
    [GeneratedRegex(@"/BaseFont\s*/")] private static partial Regex BaseFont();
    [GeneratedRegex(@"/FontFile\d?\b")] private static partial Regex EmbeddedFontFile();
    [GeneratedRegex(@"/BaseFont\s*/[A-Z]{6}\+")] private static partial Regex SubsetBaseFont();
    [GeneratedRegex(@"/ToUnicode\s+\d+\s+0\s+R")] private static partial Regex ToUnicode();
    [GeneratedRegex(@"/Subtype\s*/Image\b")] private static partial Regex ImageXObject();
    [GeneratedRegex(@"/SMask\s+\d+\s+0\s+R")] private static partial Regex SoftMask();
    [GeneratedRegex(@"(?s)(?<num>\d+)\s+0\s+obj\s*<<(?<dict>(?:[^<>]|<(?!<)|>(?!>))*?)>>\s*stream\r?\n")] private static partial Regex StreamObject();
    [GeneratedRegex(@"/Length\s+(\d+)")] private static partial Regex Length();
    [GeneratedRegex(@"(?<![\w/])(?:Tj|TJ)\b")] private static partial Regex TextShow();
    [GeneratedRegex(@"(?<![\w/])re\b")] private static partial Regex Rectangle();
    [GeneratedRegex(@"(?<![\w/])[ml]\b")] private static partial Regex PathSegment();
    [GeneratedRegex(@"(?<![\w/])Do\b")] private static partial Regex ImageDraw();
}
