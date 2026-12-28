using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;

namespace Microsoft.ReportingServices.Rendering.ImageRenderer
{
    internal sealed class ManagedPdfLink
    {
        internal int PageIndex;

        // Page relative millimetres, top-left origin.
        internal RectangleF Rectangle;

        internal string Uri;
    }

    internal sealed class ManagedPdfLabelPoint
    {
        internal int PageIndex;

        // Page relative millimetres, top-left origin.
        internal PointF Point;
    }

    // The NT PDF writer exposes no API for outlines or link annotations, so the finished document is
    // amended with a standard incremental update: the outline and annotation objects are appended, the
    // affected page objects and the catalog are rewritten, and a new cross-reference section points at
    // them while every original byte (including the compressed content streams) stays untouched.
    internal static class ManagedPdfPostProcessor
    {
        private const float PointsPerMillimeter = 2.834646f;

        private const int ObjectReadWindow = 65536;

        private static readonly UnicodeEncoding s_unicodeEncoding = new UnicodeEncoding(bigEndian: true, byteOrderMark: false);

        internal static byte[] Append(byte[] pdf, List<ManagedPdfLink> links, PDFLabel documentMapRoot, Dictionary<string, ManagedPdfLabelPoint> labelPoints, List<SizeF> pageSizes)
        {
            try
            {
                return AppendCore(pdf, links, documentMapRoot, labelPoints, pageSizes);
            }
            catch (Exception)
            {
                // A missing bookmark or link must never break the export: fall back to the untouched document.
                return pdf;
            }
        }

        private static byte[] AppendCore(byte[] pdf, List<ManagedPdfLink> links, PDFLabel documentMapRoot, Dictionary<string, ManagedPdfLabelPoint> labelPoints, List<SizeF> pageSizes)
        {
            int previousXref = FindStartXref(pdf);
            if (previousXref <= 0)
            {
                return pdf;
            }
            Dictionary<int, long> offsets = new Dictionary<int, long>();
            if (!TryParseXref(pdf, previousXref, offsets, out int size, out int rootId, out int rootGen, out int infoId, out int infoGen) || rootId <= 0)
            {
                return pdf;
            }
            List<int> pages = CollectPages(pdf, offsets, rootId);
            if (pages.Count == 0)
            {
                return pdf;
            }
            Dictionary<int, string> pageBodies = new Dictionary<int, string>();
            for (int i = 0; i < pages.Count; i++)
            {
                if (!TryGetObject(pdf, offsets, pages[i], out string pageBody))
                {
                    return pdf;
                }
                pageBodies[pages[i]] = pageBody;
            }
            OutlineBuilder builder = new OutlineBuilder(pages, pageBodies, pageSizes, labelPoints ?? new Dictionary<string, ManagedPdfLabelPoint>(), size);
            Dictionary<int, List<int>> annotations = new Dictionary<int, List<int>>();
            if (links != null)
            {
                foreach (ManagedPdfLink link in links)
                {
                    if (link == null || string.IsNullOrEmpty(link.Uri) || link.PageIndex < 0 || link.PageIndex >= pages.Count || link.PageIndex >= pageSizes.Count)
                    {
                        continue;
                    }
                    Box box = GetMediaBox(pageBodies[pages[link.PageIndex]], link.PageIndex, pageSizes);
                    float left = box.Left + link.Rectangle.Left * box.ScaleX(pageSizes[link.PageIndex]);
                    float right = box.Left + link.Rectangle.Right * box.ScaleX(pageSizes[link.PageIndex]);
                    float top = box.Top - link.Rectangle.Top * box.ScaleY(pageSizes[link.PageIndex]);
                    float bottom = box.Top - link.Rectangle.Bottom * box.ScaleY(pageSizes[link.PageIndex]);
                    StringBuilder sb = new StringBuilder();
                    sb.Append("<< /Border [0 0 0] /Subtype /Link /A << /URI (");
                    sb.Append(EscapeString(link.Uri));
                    sb.Append(") /IsMap false /Type /Action /S /URI >> /Type /Annot /Rect [");
                    sb.Append(Format(left)).Append(' ').Append(Format(bottom)).Append(' ').Append(Format(right)).Append(' ').Append(Format(top));
                    sb.Append("] >>");
                    int id = builder.NextId++;
                    builder.Objects.Add(new KeyValuePair<int, string>(id, sb.ToString()));
                    if (!annotations.TryGetValue(link.PageIndex, out List<int> list))
                    {
                        annotations[link.PageIndex] = list = new List<int>();
                    }
                    list.Add(id);
                }
            }
            int outlinesId = -1;
            if (documentMapRoot != null && documentMapRoot.Children != null && documentMapRoot.Children.Count > 0 && builder.Points.Count > 0)
            {
                int candidate = builder.NextId++;
                int count = builder.WriteLevel(documentMapRoot.Children, candidate, out int firstId, out int lastId);
                if (count > 0)
                {
                    outlinesId = candidate;
                    builder.Objects.Add(new KeyValuePair<int, string>(outlinesId, "<< /Type /Outlines /First " + firstId.ToString(CultureInfo.InvariantCulture) + " 0 R /Last " + lastId.ToString(CultureInfo.InvariantCulture) + " 0 R /Count " + count.ToString(CultureInfo.InvariantCulture) + " >>"));
                }
            }
            List<int> annotatedPages = new List<int>(annotations.Keys);
            annotatedPages.Sort();
            foreach (int pageIndex in annotatedPages)
            {
                int pageId = pages[pageIndex];
                builder.Objects.Add(new KeyValuePair<int, string>(pageId, AddAnnots(pageBodies[pageId], annotations[pageIndex])));
            }
            if (outlinesId >= 0 && TryGetObject(pdf, offsets, rootId, out string catalog) && catalog.IndexOf("/Outlines", StringComparison.Ordinal) < 0)
            {
                builder.Objects.Add(new KeyValuePair<int, string>(rootId, AppendToDictionary(catalog, " /Outlines " + outlinesId.ToString(CultureInfo.InvariantCulture) + " 0 R")));
            }
            if (builder.Objects.Count == 0)
            {
                return pdf;
            }
            return WriteUpdate(pdf, previousXref, size, rootId, rootGen, infoId, infoGen, builder.Objects);
        }

        private static byte[] WriteUpdate(byte[] pdf, int previousXref, int size, int rootId, int rootGen, int infoId, int infoGen, List<KeyValuePair<int, string>> objects)
        {
            using MemoryStream appended = new MemoryStream();
            appended.WriteByte((byte)'\n');
            Dictionary<int, long> newOffsets = new Dictionary<int, long>();
            foreach (KeyValuePair<int, string> obj in objects)
            {
                newOffsets[obj.Key] = pdf.Length + appended.Position;
                WriteAscii(appended, obj.Key.ToString(CultureInfo.InvariantCulture) + " 0 obj\n" + obj.Value + "\nendobj\n");
            }
            int xrefOffset = (int)(pdf.Length + appended.Position);
            List<int> ids = new List<int>(newOffsets.Keys);
            ids.Sort();
            StringBuilder xref = new StringBuilder();
            xref.Append("xref\n");
            int index = 0;
            while (index < ids.Count)
            {
                int start = index;
                while (index + 1 < ids.Count && ids[index + 1] == ids[index] + 1)
                {
                    index++;
                }
                xref.Append(ids[start].ToString(CultureInfo.InvariantCulture)).Append(' ').Append((index - start + 1).ToString(CultureInfo.InvariantCulture)).Append('\n');
                for (int i = start; i <= index; i++)
                {
                    xref.Append(newOffsets[ids[i]].ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \r\n");
                }
                index++;
            }
            int newSize = Math.Max(size, ids[ids.Count - 1] + 1);
            xref.Append("trailer\n<< /Size ").Append(newSize.ToString(CultureInfo.InvariantCulture));
            xref.Append(" /Root ").Append(rootId.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(rootGen.ToString(CultureInfo.InvariantCulture)).Append(" R");
            if (infoId > 0)
            {
                xref.Append(" /Info ").Append(infoId.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(infoGen.ToString(CultureInfo.InvariantCulture)).Append(" R");
            }
            xref.Append(" /Prev ").Append(previousXref.ToString(CultureInfo.InvariantCulture)).Append(" >>\n");
            xref.Append("startxref\n").Append(xrefOffset.ToString(CultureInfo.InvariantCulture)).Append("\n%%EOF\n");
            WriteAscii(appended, xref.ToString());
            byte[] result = new byte[pdf.Length + (int)appended.Length];
            Buffer.BlockCopy(pdf, 0, result, 0, pdf.Length);
            Buffer.BlockCopy(appended.GetBuffer(), 0, result, pdf.Length, (int)appended.Length);
            return result;
        }

        private sealed class OutlineBuilder
        {
            private readonly List<int> m_pages;

            private readonly Dictionary<int, string> m_pageBodies;

            private readonly List<SizeF> m_pageSizes;

            internal readonly Dictionary<string, ManagedPdfLabelPoint> Points;

            internal readonly List<KeyValuePair<int, string>> Objects = new List<KeyValuePair<int, string>>();

            internal int NextId;

            internal OutlineBuilder(List<int> pages, Dictionary<int, string> pageBodies, List<SizeF> pageSizes, Dictionary<string, ManagedPdfLabelPoint> points, int firstId)
            {
                m_pages = pages;
                m_pageBodies = pageBodies;
                m_pageSizes = pageSizes;
                Points = points;
                NextId = firstId;
            }

            internal int WriteLevel(List<PDFLabel> labels, int parentId, out int firstId, out int lastId)
            {
                firstId = (lastId = -1);
                List<KeyValuePair<PDFLabel, ManagedPdfLabelPoint>> resolved = new List<KeyValuePair<PDFLabel, ManagedPdfLabelPoint>>();
                if (labels != null)
                {
                    foreach (PDFLabel label in labels)
                    {
                        if (Points.TryGetValue(label.UniqueName, out ManagedPdfLabelPoint point) && point.PageIndex >= 0 && point.PageIndex < m_pages.Count && point.PageIndex < m_pageSizes.Count)
                        {
                            resolved.Add(new KeyValuePair<PDFLabel, ManagedPdfLabelPoint>(label, point));
                        }
                    }
                }
                if (resolved.Count == 0)
                {
                    return 0;
                }
                int[] ids = new int[resolved.Count];
                for (int i = 0; i < ids.Length; i++)
                {
                    ids[i] = NextId++;
                }
                firstId = ids[0];
                lastId = ids[ids.Length - 1];
                for (int i = 0; i < resolved.Count; i++)
                {
                    PDFLabel label = resolved[i].Key;
                    ManagedPdfLabelPoint point = resolved[i].Value;
                    int childCount = WriteLevel(label.Children, ids[i], out int firstChildId, out int lastChildId);
                    Box box = GetMediaBox(m_pageBodies[m_pages[point.PageIndex]], point.PageIndex, m_pageSizes);
                    float x = box.Left + point.Point.X * box.ScaleX(m_pageSizes[point.PageIndex]);
                    float y = box.Top - point.Point.Y * box.ScaleY(m_pageSizes[point.PageIndex]);
                    StringBuilder sb = new StringBuilder();
                    sb.Append("<< /Title ").Append(UnicodeString(label.Label));
                    sb.Append(" /Parent ").Append(parentId.ToString(CultureInfo.InvariantCulture)).Append(" 0 R");
                    sb.Append(" /Dest [").Append(m_pages[point.PageIndex].ToString(CultureInfo.InvariantCulture)).Append(" 0 R /XYZ ");
                    sb.Append(Format(x)).Append(' ').Append(Format(y)).Append(" null]");
                    if (childCount > 0)
                    {
                        sb.Append(" /First ").Append(firstChildId.ToString(CultureInfo.InvariantCulture)).Append(" 0 R");
                        sb.Append(" /Last ").Append(lastChildId.ToString(CultureInfo.InvariantCulture)).Append(" 0 R");
                        sb.Append(" /Count ").Append(childCount.ToString(CultureInfo.InvariantCulture));
                    }
                    if (i > 0)
                    {
                        sb.Append(" /Prev ").Append(ids[i - 1].ToString(CultureInfo.InvariantCulture)).Append(" 0 R");
                    }
                    if (i < ids.Length - 1)
                    {
                        sb.Append(" /Next ").Append(ids[i + 1].ToString(CultureInfo.InvariantCulture)).Append(" 0 R");
                    }
                    sb.Append(" >>");
                    Objects.Add(new KeyValuePair<int, string>(ids[i], sb.ToString()));
                }
                return resolved.Count;
            }
        }

        private struct Box
        {
            internal float Left;

            internal float Bottom;

            internal float Right;

            internal float Top;

            internal float ScaleX(SizeF pageSize)
            {
                return (Right - Left) / Math.Max(0.001f, pageSize.Width);
            }

            internal float ScaleY(SizeF pageSize)
            {
                return (Top - Bottom) / Math.Max(0.001f, pageSize.Height);
            }
        }

        private static int FindStartXref(byte[] pdf)
        {
            int length = Math.Min(2048, pdf.Length);
            string tail = Encoding.ASCII.GetString(pdf, pdf.Length - length, length);
            int index = tail.LastIndexOf("startxref", StringComparison.Ordinal);
            if (index < 0)
            {
                return -1;
            }
            int pos = index + "startxref".Length;
            return TryReadInt(tail, ref pos, out int value) ? value : -1;
        }

        private static bool TryParseXref(byte[] pdf, int xrefOffset, Dictionary<int, long> offsets, out int size, out int rootId, out int rootGen, out int infoId, out int infoGen)
        {
            size = 0;
            rootId = 0;
            rootGen = 0;
            infoId = 0;
            infoGen = 0;
            if (xrefOffset < 0 || xrefOffset >= pdf.Length)
            {
                return false;
            }
            string text = Encoding.ASCII.GetString(pdf, xrefOffset, pdf.Length - xrefOffset);
            int pos = SkipWhitespace(text, 0);
            if (!MatchAt(text, pos, "xref"))
            {
                return false;
            }
            pos += 4;
            while (true)
            {
                pos = SkipWhitespace(text, pos);
                if (MatchAt(text, pos, "trailer"))
                {
                    pos += 7;
                    break;
                }
                if (!TryReadInt(text, ref pos, out int first) || !TryReadInt(text, ref pos, out int count))
                {
                    return false;
                }
                for (int i = 0; i < count; i++)
                {
                    if (!TryReadLong(text, ref pos, out long offset) || !TryReadInt(text, ref pos, out int generation))
                    {
                        return false;
                    }
                    pos = SkipWhitespace(text, pos);
                    if (pos >= text.Length)
                    {
                        return false;
                    }
                    char flag = text[pos++];
                    if (flag == 'n')
                    {
                        offsets[first + i] = offset;
                    }
                }
            }
            pos = SkipWhitespace(text, pos);
            if (!MatchAt(text, pos, "<<"))
            {
                return false;
            }
            int end = FindDictionaryEnd(text, pos);
            if (end < 0)
            {
                return false;
            }
            string trailer = text.Substring(pos, end - pos);
            size = ReadInt(trailer, "/Size");
            ReadReference(trailer, "/Root", out rootId, out rootGen);
            ReadReference(trailer, "/Info", out infoId, out infoGen);
            return size > 0;
        }

        private static int FindDictionaryEnd(string text, int start)
        {
            int depth = 0;
            for (int i = start; i < text.Length - 1; i++)
            {
                if (text[i] == '<' && text[i + 1] == '<')
                {
                    depth++;
                    i++;
                }
                else if (text[i] == '>' && text[i + 1] == '>')
                {
                    depth--;
                    i++;
                    if (depth == 0)
                    {
                        return i + 1;
                    }
                }
            }
            return -1;
        }

        private static List<int> CollectPages(byte[] pdf, Dictionary<int, long> offsets, int rootId)
        {
            List<int> pages = new List<int>();
            if (rootId <= 0 || !TryGetObject(pdf, offsets, rootId, out string catalog))
            {
                return pages;
            }
            int pagesId = ReadInt(catalog, "/Pages");
            if (pagesId > 0)
            {
                CollectPages(pdf, offsets, pagesId, pages, 0);
            }
            return pages;
        }

        private static void CollectPages(byte[] pdf, Dictionary<int, long> offsets, int id, List<int> pages, int depth)
        {
            if (depth > 32 || !TryGetObject(pdf, offsets, id, out string body))
            {
                return;
            }
            if (HasType(body, "Pages"))
            {
                foreach (int kid in ReadReferences(body, "/Kids"))
                {
                    CollectPages(pdf, offsets, kid, pages, depth + 1);
                }
            }
            else if (HasType(body, "Page"))
            {
                pages.Add(id);
            }
        }

        private static bool TryGetObject(byte[] pdf, Dictionary<int, long> offsets, int id, out string body)
        {
            body = null;
            if (!offsets.TryGetValue(id, out long offset) || offset < 0 || offset >= pdf.Length)
            {
                return false;
            }
            int length = (int)Math.Min(pdf.Length - offset, ObjectReadWindow);
            string text = Encoding.ASCII.GetString(pdf, (int)offset, length);
            int pos = 0;
            if (!TryReadInt(text, ref pos, out int objectId) || objectId != id || !TryReadInt(text, ref pos, out int _))
            {
                return false;
            }
            pos = SkipWhitespace(text, pos);
            if (!MatchAt(text, pos, "obj"))
            {
                return false;
            }
            pos += 3;
            int end = text.IndexOf("endobj", pos, StringComparison.Ordinal);
            if (end < 0)
            {
                return false;
            }
            string content = text.Substring(pos, end - pos).Trim();
            // Only plain dictionaries are rewritten; streams and other object kinds are left alone.
            if (content.IndexOf("stream", StringComparison.Ordinal) >= 0 || !content.StartsWith("<<", StringComparison.Ordinal) || !content.EndsWith(">>", StringComparison.Ordinal))
            {
                return false;
            }
            body = content;
            return true;
        }

        private static bool HasType(string body, string name)
        {
            int index = body.IndexOf("/Type", StringComparison.Ordinal);
            if (index < 0)
            {
                return false;
            }
            int pos = SkipWhitespace(body, index + 5);
            if (pos >= body.Length || body[pos] != '/')
            {
                return false;
            }
            pos++;
            int start = pos;
            while (pos < body.Length && char.IsLetter(body[pos]))
            {
                pos++;
            }
            return pos - start == name.Length && string.CompareOrdinal(body, start, name, 0, name.Length) == 0;
        }

        private static List<int> ReadReferences(string dict, string key)
        {
            List<int> result = new List<int>();
            int index = dict.IndexOf(key, StringComparison.Ordinal);
            if (index < 0)
            {
                return result;
            }
            int open = dict.IndexOf('[', index + key.Length);
            if (open < 0)
            {
                return result;
            }
            int close = dict.IndexOf(']', open);
            if (close < 0)
            {
                close = dict.Length;
            }
            int pos = open + 1;
            while (pos < close)
            {
                pos = SkipWhitespace(dict, pos);
                if (pos >= close || !TryReadInt(dict, ref pos, out int id))
                {
                    break;
                }
                TryReadInt(dict, ref pos, out int generation);
                pos = SkipWhitespace(dict, pos);
                if (pos < close && dict[pos] == 'R')
                {
                    pos++;
                }
                result.Add(id);
            }
            return result;
        }

        private static int ReadInt(string dict, string key)
        {
            int index = dict.IndexOf(key, StringComparison.Ordinal);
            if (index < 0)
            {
                return 0;
            }
            int pos = index + key.Length;
            return TryReadInt(dict, ref pos, out int value) ? value : 0;
        }

        private static void ReadReference(string dict, string key, out int id, out int generation)
        {
            id = 0;
            generation = 0;
            int index = dict.IndexOf(key, StringComparison.Ordinal);
            if (index < 0)
            {
                return;
            }
            int pos = index + key.Length;
            if (!TryReadInt(dict, ref pos, out id))
            {
                id = 0;
                return;
            }
            TryReadInt(dict, ref pos, out generation);
        }

        private static Box GetMediaBox(string pageBody, int pageIndex, List<SizeF> pageSizes)
        {
            int index = pageBody.IndexOf("/MediaBox", StringComparison.Ordinal);
            if (index >= 0)
            {
                int open = pageBody.IndexOf('[', index);
                int close = open < 0 ? -1 : pageBody.IndexOf(']', open);
                if (open >= 0 && close > open)
                {
                    int pos = open + 1;
                    if (TryReadFloat(pageBody, ref pos, out float x0) && TryReadFloat(pageBody, ref pos, out float y0) && TryReadFloat(pageBody, ref pos, out float x1) && TryReadFloat(pageBody, ref pos, out float y1))
                    {
                        return new Box
                        {
                            Left = Math.Min(x0, x1),
                            Bottom = Math.Min(y0, y1),
                            Right = Math.Max(x0, x1),
                            Top = Math.Max(y0, y1)
                        };
                    }
                }
            }
            float width = pageIndex < pageSizes.Count ? pageSizes[pageIndex].Width * PointsPerMillimeter : 595.28f;
            float height = pageIndex < pageSizes.Count ? pageSizes[pageIndex].Height * PointsPerMillimeter : 841.89f;
            return new Box
            {
                Left = 0f,
                Bottom = 0f,
                Right = width,
                Top = height
            };
        }

        private static string AddAnnots(string dictionary, List<int> ids)
        {
            StringBuilder refs = new StringBuilder();
            foreach (int id in ids)
            {
                refs.Append(' ').Append(id.ToString(CultureInfo.InvariantCulture)).Append(" 0 R");
            }
            string trimmed = TrimDictionaryEnd(dictionary);
            int annots = trimmed.IndexOf("/Annots", StringComparison.Ordinal);
            if (annots >= 0)
            {
                int open = trimmed.IndexOf('[', annots);
                if (open >= 0)
                {
                    return trimmed.Insert(open + 1, refs.ToString()) + " >>";
                }
            }
            return trimmed + " /Annots [" + refs + " ] >>";
        }

        private static string AppendToDictionary(string dictionary, string extra)
        {
            return TrimDictionaryEnd(dictionary) + extra + " >>";
        }

        private static string TrimDictionaryEnd(string dictionary)
        {
            string trimmed = dictionary.TrimEnd();
            if (trimmed.EndsWith(">>", StringComparison.Ordinal))
            {
                trimmed = trimmed.Substring(0, trimmed.Length - 2);
            }
            return trimmed;
        }

        private static string EscapeString(string text)
        {
            StringBuilder sb = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                switch (c)
                {
                case '(':
                case ')':
                case '\\':
                    sb.Append('\\').Append(c);
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\r':
                    sb.Append("\\r");
                    break;
                case '\t':
                    sb.Append("\\t");
                    break;
                case '\b':
                    sb.Append("\\b");
                    break;
                case '\f':
                    sb.Append("\\f");
                    break;
                default:
                    sb.Append(c);
                    break;
                }
            }
            return sb.ToString();
        }

        private static string UnicodeString(string text)
        {
            StringBuilder sb = new StringBuilder("<FEFF");
            byte[] bytes = s_unicodeEncoding.GetBytes(text ?? string.Empty);
            for (int i = 0; i < bytes.Length; i++)
            {
                sb.Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
            }
            return sb.Append('>').ToString();
        }

        private static string Format(float value)
        {
            if (Math.Abs(value - (float)Math.Round(value)) < 0.0005f)
            {
                return ((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
            }
            return value.ToString("0.0##", CultureInfo.InvariantCulture);
        }

        private static void WriteAscii(Stream stream, string text)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
        }

        private static int SkipWhitespace(string text, int pos)
        {
            while (pos < text.Length && (text[pos] == ' ' || text[pos] == '\r' || text[pos] == '\n' || text[pos] == '\t' || text[pos] == '\f' || text[pos] == '\0'))
            {
                pos++;
            }
            return pos;
        }

        private static bool MatchAt(string text, int pos, string expected)
        {
            return pos >= 0 && pos + expected.Length <= text.Length && string.CompareOrdinal(text, pos, expected, 0, expected.Length) == 0;
        }

        private static bool TryReadInt(string text, ref int pos, out int value)
        {
            if (TryReadLong(text, ref pos, out long longValue) && longValue >= int.MinValue && longValue <= int.MaxValue)
            {
                value = (int)longValue;
                return true;
            }
            value = 0;
            return false;
        }

        private static bool TryReadLong(string text, ref int pos, out long value)
        {
            value = 0L;
            pos = SkipWhitespace(text, pos);
            if (pos >= text.Length)
            {
                return false;
            }
            bool negative = false;
            if (text[pos] == '+' || text[pos] == '-')
            {
                negative = text[pos] == '-';
                pos++;
            }
            int start = pos;
            long result = 0L;
            while (pos < text.Length && text[pos] >= '0' && text[pos] <= '9')
            {
                result = result * 10 + (text[pos] - '0');
                pos++;
            }
            if (pos == start)
            {
                return false;
            }
            value = negative ? -result : result;
            return true;
        }

        private static bool TryReadFloat(string text, ref int pos, out float value)
        {
            value = 0f;
            pos = SkipWhitespace(text, pos);
            int start = pos;
            if (pos < text.Length && (text[pos] == '+' || text[pos] == '-'))
            {
                pos++;
            }
            while (pos < text.Length && ((text[pos] >= '0' && text[pos] <= '9') || text[pos] == '.'))
            {
                pos++;
            }
            if (pos == start)
            {
                return false;
            }
            return float.TryParse(text.Substring(start, pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
    }
}
