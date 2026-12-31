using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ZupuEditor.Pdf;

/// <summary>
/// 纯托管 TrueType 工具：
/// * 从 .ttc 中取出第一个字体面，并重建为独立 TTF；
/// * 改写 name 表，使每个加载的字体拥有唯一的内部族名（PDFsharp 以内部族名缓存字体，
///   同名会导致第二个字体加载失败，例如“默认子集宋体”和“系统宋体”同时使用）；
/// * 解析 cmap（格式 4 / 12）用于缺字检查，解析 hhea/head 用于与 Skia 一致的字体度量。
/// </summary>
internal static class TrueTypeUtil
{
    public sealed class FontData
    {
        public byte[] Bytes;
        public string FamilyName;
        public CmapTable Cmap;
        public int UnitsPerEm;
        public int Ascender;
    }

    public static FontData Load(byte[] raw, string uniqueFamily)
    {
        byte[] ttf = ExtractFirstFace(raw);
        byte[] header = Slice(ttf, 0, 12);
        var tables = ReadTableList(ttf);

        int nameIndex = tables.FindIndex(t => t.Tag == "name");
        if (nameIndex >= 0)
        {
            tables[nameIndex] = ("name", RenameNameTable(tables[nameIndex].Data, uniqueFamily));
            ttf = BuildFont(header, tables);
        }

        var byTag = ReadTableList(ttf).ToDictionary(t => t.Tag, t => t.Data);
        if (!byTag.TryGetValue("cmap", out var cmap)) throw new InvalidDataException("字体缺少 cmap 表。");
        if (!byTag.TryGetValue("head", out var head)) throw new InvalidDataException("字体缺少 head 表。");
        if (!byTag.TryGetValue("hhea", out var hhea)) throw new InvalidDataException("字体缺少 hhea 表。");

        return new FontData
        {
            Bytes = ttf,
            FamilyName = uniqueFamily,
            Cmap = CmapTable.Parse(cmap),
            UnitsPerEm = U16(head, 18),
            Ascender = I16(hhea, 4),
        };
    }

    // ---------------- 表结构解析 / 重建 ----------------

    private static byte[] ExtractFirstFace(byte[] raw)
    {
        if (raw == null || raw.Length < 12) throw new InvalidDataException("字体文件过小。");
        if (!IsTag(raw, 0, "ttcf"))
        {
            return BuildFont(Slice(raw, 0, 12), ReadTableList(raw));
        }

        int numFonts = I32(raw, 8);
        if (numFonts <= 0) throw new InvalidDataException("TTC 中没有字体。");
        int sfnt = I32(raw, 12);
        if (sfnt <= 0 || sfnt + 12 > raw.Length) throw new InvalidDataException("TTC 字体面偏移无效。");
        return BuildFont(Slice(raw, sfnt, 12), ReadTableList(raw, sfnt));
    }

    private static List<(string Tag, byte[] Data)> ReadTableList(byte[] font, int sfnt = 0)
    {
        if (sfnt < 0 || sfnt + 12 > font.Length) throw new InvalidDataException("字体头部无效。");
        int numTables = U16(font, sfnt + 4);
        var list = new List<(string, byte[])>(numTables);
        for (int i = 0; i < numTables; i++)
        {
            int p = sfnt + 12 + i * 16;
            if (p + 16 > font.Length) throw new InvalidDataException("字体表目录无效。");
            string tag = Encoding.ASCII.GetString(font, p, 4);
            int offset = I32(font, p + 8);
            int length = I32(font, p + 12);
            if (offset < 0 || length < 0 || offset + length > font.Length)
                throw new InvalidDataException("字体表越界：" + tag);
            list.Add((tag, Slice(font, offset, length)));
        }
        return list;
    }

    private static byte[] BuildFont(byte[] header, List<(string Tag, byte[] Data)> tables)
    {
        int numTables = tables.Count;
        int headerLen = 12 + numTables * 16;
        int total = headerLen;
        var offsets = new int[numTables];
        for (int i = 0; i < numTables; i++)
        {
            offsets[i] = total;
            total += (tables[i].Data.Length + 3) & ~3;
        }
        var result = new byte[total];
        Array.Copy(header, 0, result, 0, 12);

        for (int i = 0; i < numTables; i++)
        {
            var (tag, data) = tables[i];
            uint checksum = TableChecksum(data, tag == "head");
            int p = 12 + i * 16;
            Encoding.ASCII.GetBytes(tag, 0, 4, result, p);
            Put32(result, p + 4, checksum);
            Put32(result, p + 8, (uint)offsets[i]);
            Put32(result, p + 12, (uint)data.Length);
            Array.Copy(data, 0, result, offsets[i], data.Length);
        }

        // 更新 head.checkSumAdjustment；表记录里的 head 校验和按 adjustment=0 计算。
        int headIndex = tables.FindIndex(t => t.Tag == "head");
        if (headIndex >= 0)
        {
            int headPos = offsets[headIndex];
            result[headPos + 8] = 0; result[headPos + 9] = 0; result[headPos + 10] = 0; result[headPos + 11] = 0;
            uint sum = 0;
            for (int p = 0; p < result.Length; p += 4)
            {
                uint v = ((uint)result[p] << 24) | ((uint)result[p + 1] << 16) | ((uint)result[p + 2] << 8) | result[p + 3];
                sum = unchecked(sum + v);
            }
            Put32(result, headPos + 8, unchecked(0xB1B0AFBAu - sum));
        }
        return result;
    }

    private static uint TableChecksum(byte[] data, bool zeroHeadAdjustment)
    {
        uint sum = 0;
        for (int p = 0; p < data.Length; p += 4)
        {
            uint v = 0;
            for (int k = 0; k < 4; k++)
            {
                int i = p + k;
                byte b = i < data.Length ? data[i] : (byte)0;
                if (zeroHeadAdjustment && i >= 8 && i < 12) b = 0;
                v = (v << 8) | b;
            }
            sum = unchecked(sum + v);
        }
        return sum;
    }

    // ---------------- name 表唯一化 ----------------

    private static byte[] RenameNameTable(byte[] table, string uniqueFamily)
    {
        int count = U16(table, 2);
        int stringOffset = U16(table, 4);
        var records = new List<(int Platform, int Encoding, int Language, int NameId, byte[] Value)>();

        for (int i = 0; i < count; i++)
        {
            int p = 6 + i * 12;
            int platform = U16(table, p);
            int encoding = U16(table, p + 2);
            int language = U16(table, p + 4);
            int nameId = U16(table, p + 6);
            int len = U16(table, p + 8);
            int off = U16(table, p + 10);
            byte[] value = Slice(table, stringOffset + off, len);
            if (nameId == 1 || nameId == 3 || nameId == 4 || nameId == 6 || nameId == 16 || nameId == 21)
                value = EncodeName(uniqueFamily, platform);
            else if (nameId == 2 || nameId == 17 || nameId == 22)
                value = EncodeName("Regular", platform);
            records.Add((platform, encoding, language, nameId, value));
        }

        var strings = new MemoryStream();
        int newStringOffset = 6 + count * 12;
        var result = new byte[newStringOffset + records.Sum(r => r.Value.Length)];
        result[0] = 0; result[1] = 0;                    // format 0
        result[2] = (byte)(count >> 8); result[3] = (byte)count;
        result[4] = (byte)(newStringOffset >> 8); result[5] = (byte)newStringOffset;
        int stringPos = newStringOffset;
        for (int i = 0; i < count; i++)
        {
            var r = records[i];
            int p = 6 + i * 12;
            result[p] = (byte)(r.Platform >> 8); result[p + 1] = (byte)r.Platform;
            result[p + 2] = (byte)(r.Encoding >> 8); result[p + 3] = (byte)r.Encoding;
            result[p + 4] = (byte)(r.Language >> 8); result[p + 5] = (byte)r.Language;
            result[p + 6] = (byte)(r.NameId >> 8); result[p + 7] = (byte)r.NameId;
            result[p + 8] = (byte)(r.Value.Length >> 8); result[p + 9] = (byte)r.Value.Length;
            result[p + 10] = (byte)((stringPos - newStringOffset) >> 8); result[p + 11] = (byte)(stringPos - newStringOffset);
            Array.Copy(r.Value, 0, result, stringPos, r.Value.Length);
            stringPos += r.Value.Length;
        }
        return result;
    }

    private static byte[] EncodeName(string value, int platform)
    {
        if (platform == 3 || platform == 0) return Encoding.BigEndianUnicode.GetBytes(value);
        return Encoding.ASCII.GetBytes(value);
    }

    // ---------------- cmap ----------------

    public sealed class CmapTable
    {
        private readonly byte[] _data;
        private readonly int _offset;
        private readonly int _format;

        private CmapTable(byte[] data, int offset, int format)
        {
            _data = data; _offset = offset; _format = format;
        }

        public static CmapTable Parse(byte[] cmap)
        {
            int numTables = U16(cmap, 2);
            int bestScore = -1, bestOffset = 0, bestFormat = -1;
            for (int i = 0; i < numTables; i++)
            {
                int p = 4 + i * 8;
                int platform = U16(cmap, p);
                int encoding = U16(cmap, p + 2);
                int offset = I32(cmap, p + 4);
                if (offset < 0 || offset + 6 > cmap.Length) continue;
                int format = U16(cmap, offset);
                int score = format switch
                {
                    12 => platform == 3 && encoding == 10 ? 60 : (platform == 0 ? 55 : 20),
                    4 => platform == 3 && encoding == 1 ? 50 : (platform == 0 ? 45 : 30),
                    _ => -1,
                };
                if (score > bestScore) { bestScore = score; bestOffset = offset; bestFormat = format; }
            }
            if (bestFormat < 0) throw new InvalidDataException("字体没有可用的 Unicode cmap 子表。");
            return new CmapTable(cmap, bestOffset, bestFormat);
        }

        public int GlyphId(int codePoint)
        {
            if (codePoint < 0) return 0;
            if (_format == 12) return GlyphId12(codePoint);
            if (codePoint > 0xFFFF) return 0;
            return GlyphId4(codePoint);
        }

        private int GlyphId12(int cp)
        {
            int groups = I32(_data, _offset + 12);
            int lo = 0, hi = groups - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                int p = _offset + 16 + mid * 12;
                int start = I32(_data, p);
                int end = I32(_data, p + 4);
                if (cp < start) hi = mid - 1;
                else if (cp > end) lo = mid + 1;
                else return I32(_data, p + 8) + (cp - start);
            }
            return 0;
        }

        private int GlyphId4(int cp)
        {
            int segCount = U16(_data, _offset + 6) / 2;
            int endCodes = _offset + 14;
            int startCodes = endCodes + segCount * 2 + 2;
            int deltas = startCodes + segCount * 2;
            int rangeOffsets = deltas + segCount * 2;
            int glyphArray = rangeOffsets + segCount * 2;

            int lo = 0, hi = segCount - 1, seg = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                int end = U16(_data, endCodes + mid * 2);
                if (cp > end) lo = mid + 1;
                else { seg = mid; hi = mid - 1; }
            }
            if (seg < 0) return 0;
            int start = U16(_data, startCodes + seg * 2);
            if (cp < start) return 0;
            int delta = I16(_data, deltas + seg * 2);
            int range = U16(_data, rangeOffsets + seg * 2);
            int glyph;
            if (range == 0)
            {
                glyph = (cp + delta) & 0xFFFF;
            }
            else
            {
                int p = rangeOffsets + seg * 2 + range + (cp - start) * 2;
                if (p < 0 || p + 2 > _data.Length) return 0;
                glyph = U16(_data, p);
                if (glyph != 0) glyph = (glyph + delta) & 0xFFFF;
            }
            return glyph;
        }
    }

    // ---------------- 基础读取 ----------------

    private static bool IsTag(byte[] b, int p, string tag)
        => p + 4 <= b.Length && b[p] == tag[0] && b[p + 1] == tag[1] && b[p + 2] == tag[2] && b[p + 3] == tag[3];

    private static byte[] Slice(byte[] b, int offset, int length)
    {
        var r = new byte[length];
        Array.Copy(b, offset, r, 0, length);
        return r;
    }

    private static int U16(byte[] b, int p) => (b[p] << 8) | b[p + 1];
    private static int I16(byte[] b, int p) => (short)U16(b, p);
    private static int I32(byte[] b, int p) => (b[p] << 24) | (b[p + 1] << 16) | (b[p + 2] << 8) | b[p + 3];

    private static void Put32(byte[] b, int p, uint v)
    {
        b[p] = (byte)(v >> 24); b[p + 1] = (byte)(v >> 16); b[p + 2] = (byte)(v >> 8); b[p + 3] = (byte)v;
    }
}
