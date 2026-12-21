using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace YeGuo.UI.Prototype;

internal static class BlueprintCodec
{
    // YGS2: ordinary reversible share obfuscation, not encryption.
    // Frozen positional alphabets identify v2; never reorder them.
    public const string SharePrefix = "椰果：";
    private const int MinBytes = 4, MaxBytes = 58, MinSymbols = 6, MaxSymbols = 87;
    // v3 uses a reserved occupancy-mask bit and a compact 20-bit variant table.
    // The alphabets, obfuscation and legacy v2 parsing are unchanged.
    private const int VariantFlag = 1 << 10;
    // 5-bit animal + 5-bit action + 6-bit object = one 16-bit absurd mini-sentence.
    internal const string ShareAnimals = "猫狗兔熊猪羊牛马驴鸡鸭鹅猴鼠虎龙蛇狼狐鹿蛙鱼虾蟹龟蚁蜂蝶鸦鸽象狮";
    internal const string ShareActions = "吃喝啃咬吞舔叼嚼追踢摸拍抱扛推骑偷抢捡丢藏挖敲砸煮烤炒炸弹吹扔晃";
    internal const string ShareObjects = "月星云风雨雪雷光糖饼糕桃梨瓜橘枣葱蒜姜椒豆米面粥锅碗盘勺杯壶盆桶鞋袜帽裙伞灯床椅桌门墙砖书笔纸琴鼓铃锣球毯枕船车桥树花草叶石沙泥";

    // Keep the internal ten-slot string stable for the renderer and legacy import.
    public static string Format(OutfitState state)
    {
        state.Validate();
        return string.Join(",", Array.ConvertAll(state.Slots, x => x.ToString(CultureInfo.InvariantCulture)));
    }

    public static string FormatShare(OutfitState state, bool includeVariants = true)
    {
        state.Validate();
        var data = new List<byte> { 0, (byte)(includeVariants ? VariantFlag >> 8 : 0) };
        for (int i = 0; i < 10; i++)
        {
            uint value = (uint)state.Slots[i];
            if (value == 0) continue;
            data[i >> 3] |= (byte)(1 << (i & 7));
            while (value >= 128)
            {
                data.Add((byte)((value & 127) | 128));
                value >>= 7;
            }
            data.Add((byte)value);
        }
        if (includeVariants)
        {
            int variants = 0;
            for (int slot = 0; slot < 10; slot++)
                if (state.Slots[slot] != 0)
                    variants |= state.CostumeSexes[slot] << (slot * 2);
            data.Add((byte)variants);
            data.Add((byte)(variants >> 8));
            data.Add((byte)(variants >> 16));
        }
        int crc = Checksum(data, data.Count);
        data.Add((byte)(crc >> 8));
        data.Add((byte)crc);
        var text = new StringBuilder(SharePrefix);
        for (int i = 0; i < data.Count; i += 2)
        {
            int hi = data[i] ^ Mask(i);
            int lo = i + 1 < data.Count ? data[i + 1] ^ Mask(i + 1) : 0;
            int word = hi << 8 | lo;
            text.Append(ShareAnimals[word >> 11]);
            text.Append(ShareActions[(word >> 6) & 31]);
            text.Append(ShareObjects[word & 63]);
        }
        return text.ToString();
    }

    private static byte Mask(int index) => (byte)(0xA7 ^ ((index * 73 + 29) & 255));

    // CRC-16/CCITT-FALSE: accidental corruption check, not authentication.
    private static int Checksum(IList<byte> data, int count)
    {
        int crc = 0xFFFF;
        for (int i = 0; i < count; i++)
        {
            crc ^= data[i] << 8;
            for (int bit = 0; bit < 8; bit++)
                crc = ((crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1) & 0xFFFF;
        }
        return crc;
    }

    private static bool TryParseShare(string body, out int[] slots, out int[]? costumeSexes)
    {
        slots = Array.Empty<int>();
        costumeSexes = null;
        if (body.Length < MinSymbols || body.Length > MaxSymbols || body.Length % 3 != 0) return false;
        var raw = new byte[body.Length / 3 * 2];
        for (int i = 0, pos = 0; i < body.Length; i += 3)
        {
            int animal = ShareAnimals.IndexOf(body[i]);
            int action = ShareActions.IndexOf(body[i + 1]);
            int obj = ShareObjects.IndexOf(body[i + 2]);
            if (animal < 0 || action < 0 || obj < 0) return false;
            int word = animal << 11 | action << 6 | obj;
            raw[pos++] = (byte)(word >> 8);
            raw[pos++] = (byte)word;
        }
        if (raw.Length < MinBytes || raw.Length > MaxBytes) return false;
        var data = (byte[])raw.Clone();
        for (int i = 0; i < data.Length; i++) data[i] ^= Mask(i);
        int mask = data[0] | (data[1] << 8);
        if ((mask & ~(1023 | VariantFlag)) != 0) return false;
        bool hasVariants = (mask & VariantFlag) != 0;
        var parsed = new int[10];
        int index = 2;
        for (int slot = 0; slot < 10; slot++)
        {
            if ((mask & (1 << slot)) == 0) continue;
            uint value = 0;
            bool ended = false;
            for (int shift = 0; shift <= 28; shift += 7)
            {
                if (index >= data.Length - 2) return false;
                byte b = data[index++];
                if (shift == 28 && b > 7) return false;
                value |= (uint)(b & 127) << shift;
                if ((b & 128) == 0)
                {
                    if (value == 0 || (shift != 0 && b == 0)) return false;
                    ended = true;
                    break;
                }
            }
            if (!ended) return false;
            parsed[slot] = (int)value;
        }
        int[]? parsedSexes = null;
        if (hasVariants)
        {
            if (index + 3 > data.Length - 2) return false;
            int variants = data[index] | data[index + 1] << 8 | data[index + 2] << 16;
            index += 3;
            if ((variants >> 20) != 0) return false;
            parsedSexes = new int[10];
            for (int slot = 0; slot < 10; slot++)
            {
                int sex = (variants >> (slot * 2)) & 3;
                if (sex == 3 || (parsed[slot] == 0 && sex != 0)) return false;
                parsedSexes[slot] = sex;
            }
        }
        int length = index + 2;
        if (length > data.Length || length > MaxBytes || (length + 1) / 2 * 3 != body.Length)
            return false;
        // An odd-length packet leaves one zero padding byte after obfuscation.
        for (int i = length; i < raw.Length; i++)
            if (raw[i] != 0) return false;
        int crc = data[index] << 8 | data[index + 1];
        if (Checksum(data, index) != crc) return false;
        slots = parsed;
        costumeSexes = parsedSexes;
        return true;
    }

    public static string FormatNamedShare(string name, OutfitState state) =>
        "穿搭：" + (name ?? "").Trim().Replace("\r", " ").Replace("\n", " ") + "\n" + FormatShare(state);

    public static bool TryExtractNamedShare(string text, out string name, out string code)
    {
        name = "";
        code = (text ?? "").Trim();
        if (!code.StartsWith("穿搭：", StringComparison.Ordinal) && !code.StartsWith("穿搭:", StringComparison.Ordinal)) return false;
        int end = code.IndexOf('\n');
        if (end < 0) return false;
        int prefix = code[2] == '：' ? 3 : 3;
        name = code.Substring(prefix, end - prefix).Trim();
        code = code.Substring(end + 1).Trim();
        return name.Length > 0 && name.Length <= 60 && !name.Contains("\r") && !name.Contains("\n");
    }

    public static bool TryParse(string text, out int[] slots) => TryParse(text, out slots, out _);

    // A null variants array denotes a legacy code; zero in a v3 table means a shared asset.
    public static bool TryParse(string text, out int[] slots, out int[]? costumeSexes)
    {
        slots = Array.Empty<int>();
        costumeSexes = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();
        if (TryExtractNamedShare(text, out _, out var extractedCode)) text = extractedCode;
        if (text.StartsWith(SharePrefix, StringComparison.Ordinal) ||
            text.StartsWith("椰果:", StringComparison.Ordinal))
            return TryParseShare(text.Substring(SharePrefix.Length), out slots, out costumeSexes);

        if (text.StartsWith("Dress ", StringComparison.OrdinalIgnoreCase))
        {
            int index = text.IndexOf(' ', 6);
            if (index < 0 || !long.TryParse(text.Substring(6, index - 6), out long actorId) || actorId <= 0)
                return false;
            text = text.Substring(index + 1);
        }
        return TryParseSlots(text, out slots);
    }

    private static bool TryParseSlots(string text, out int[] slots)
    {
        slots = Array.Empty<int>();
        text = text.Replace("\\b", ",").Replace('\b', ',');
        var parts = text.Split(new[] { ',', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 10) return false;
        var parsed = new int[10];
        for (int i = 0; i < parsed.Length; i++)
            if (!int.TryParse(parts[i], out parsed[i]) || parsed[i] < 0) return false;
        slots = parsed;
        return true;
    }
}
