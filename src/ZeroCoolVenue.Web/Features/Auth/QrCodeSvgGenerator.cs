using System.Globalization;
using System.Text;

namespace ZeroCoolVenue.Web.Features.Auth;

/// <summary>
/// Self-contained ISO/IEC 18004 QR Code (EC Level L, Byte mode, Versions 1..10) SVG renderer.
/// Produces clean scannable SVG markup and Base64 data URIs with zero third-party dependencies.
/// </summary>
public static class QrCodeSvgGenerator
{
    private readonly record struct VersionSpec(
        int Version,
        int TotalDataCodewords,
        int EcCodewordsPerBlock,
        int Group1Blocks,
        int Group1DataCodewords,
        int Group2Blocks,
        int Group2DataCodewords,
        int[] AlignmentCenters);

    private static readonly VersionSpec[] LevelLSpecs =
    [
        new(1, 19, 7, 1, 19, 0, 0, []),
        new(2, 34, 10, 1, 34, 0, 0, [6, 18]),
        new(3, 55, 15, 1, 55, 0, 0, [6, 22]),
        new(4, 80, 20, 1, 80, 0, 0, [6, 26]),
        new(5, 108, 26, 1, 108, 0, 0, [6, 30]),
        new(6, 136, 18, 2, 68, 0, 0, [6, 34]),
        new(7, 156, 20, 2, 78, 0, 0, [6, 22, 38]),
        new(8, 194, 24, 2, 97, 0, 0, [6, 24, 42]),
        new(9, 232, 30, 2, 116, 0, 0, [6, 26, 46]),
        new(10, 274, 18, 2, 68, 2, 69, [6, 28, 50])
    ];

    private static readonly int[] VersionInfoBits =
    [
        0, 0, 0, 0, 0, 0, 0,
        0x07C94, // v7
        0x085BC, // v8
        0x09A99, // v9
        0x0A4D3  // v10
    ];

    // Precomputed 15-bit format info for EC Level L (01) and masks 0..7, XORed with 0x5412.
    private static readonly int[] FormatInfoLevelL =
    [
        0x77C4, 0x72F3, 0x7DAA, 0x789D, 0x662F, 0x6318, 0x6C41, 0x6976
    ];

    public static string GenerateSvg(string content, int quietZoneModules = 4)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        var matrix = Encode(content);
        var size = matrix.GetLength(0);
        var total = size + (quietZoneModules * 2);

        var sb = new StringBuilder(total * total * 4);
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 ");
        sb.Append(total.ToString(CultureInfo.InvariantCulture));
        sb.Append(' ');
        sb.Append(total.ToString(CultureInfo.InvariantCulture));
        sb.Append("\" shape-rendering=\"crispEdges\" role=\"img\" aria-label=\"Authenticator QR code\">");
        sb.Append("<rect width=\"100%\" height=\"100%\" fill=\"#ffffff\"/>");
        sb.Append("<path fill=\"#000000\" d=\"");

        for (var y = 0; y < size; y++)
        {
            var x = 0;
            while (x < size)
            {
                if (!matrix[y, x])
                {
                    x++;
                    continue;
                }

                var runStart = x;
                while (x < size && matrix[y, x])
                {
                    x++;
                }

                var runLen = x - runStart;
                sb.Append('M');
                sb.Append((runStart + quietZoneModules).ToString(CultureInfo.InvariantCulture));
                sb.Append(',');
                sb.Append((y + quietZoneModules).ToString(CultureInfo.InvariantCulture));
                sb.Append('h');
                sb.Append(runLen.ToString(CultureInfo.InvariantCulture));
                sb.Append("v1h-");
                sb.Append(runLen.ToString(CultureInfo.InvariantCulture));
                sb.Append('z');
            }
        }

        sb.Append("\"/></svg>");
        return sb.ToString();
    }

    public static string GenerateSvgDataUri(string content, int quietZoneModules = 4)
    {
        var svg = GenerateSvg(content, quietZoneModules);
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
        return $"data:image/svg+xml;base64,{base64}";
    }

    public static bool[,] Encode(string content)
    {
        var utf8 = Encoding.UTF8.GetBytes(content);
        var spec = SelectVersion(utf8.Length);
        var dataCodewords = BuildDataCodewords(utf8, spec);
        var allCodewords = BuildInterleavedCodewords(dataCodewords, spec);

        var size = 17 + (spec.Version * 4);
        var modules = new bool[size, size];
        var isFunction = new bool[size, size];

        DrawFunctionPatterns(modules, isFunction, spec);
        DrawCodewords(modules, isFunction, allCodewords);

        var bestMask = 0;
        var bestPenalty = int.MaxValue;
        bool[,]? bestMatrix = null;

        for (var mask = 0; mask < 8; mask++)
        {
            var candidate = (bool[,])modules.Clone();
            ApplyMask(candidate, isFunction, mask);
            DrawFormatBits(candidate, mask);
            var penalty = ComputePenalty(candidate);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                bestMask = mask;
                bestMatrix = candidate;
            }
        }

        _ = bestMask;
        return bestMatrix!;
    }

    private static VersionSpec SelectVersion(int payloadBytes)
    {
        foreach (var spec in LevelLSpecs)
        {
            var charCountBits = spec.Version <= 9 ? 8 : 16;
            var requiredBits = 4 + charCountBits + (payloadBytes * 8);
            if (requiredBits <= spec.TotalDataCodewords * 8)
            {
                return spec;
            }
        }

        throw new ArgumentException("QR payload exceeds supported Version 10 capacity.", nameof(payloadBytes));
    }

    private static byte[] BuildDataCodewords(byte[] payload, VersionSpec spec)
    {
        var bitBuffer = new List<bool>(spec.TotalDataCodewords * 8);
        AppendBits(bitBuffer, 0b0100, 4); // Byte mode
        var countBits = spec.Version <= 9 ? 8 : 16;
        AppendBits(bitBuffer, payload.Length, countBits);

        foreach (var b in payload)
        {
            AppendBits(bitBuffer, b, 8);
        }

        var capacityBits = spec.TotalDataCodewords * 8;
        var terminatorLen = Math.Min(4, capacityBits - bitBuffer.Count);
        AppendBits(bitBuffer, 0, terminatorLen);

        while (bitBuffer.Count % 8 != 0)
        {
            bitBuffer.Add(false);
        }

        var padBytes = new byte[] { 0xEC, 0x11 };
        var padIndex = 0;
        while (bitBuffer.Count < capacityBits)
        {
            AppendBits(bitBuffer, padBytes[padIndex], 8);
            padIndex ^= 1;
        }

        var codewords = new byte[spec.TotalDataCodewords];
        for (var i = 0; i < codewords.Length; i++)
        {
            byte value = 0;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (byte)((value << 1) | (bitBuffer[(i * 8) + bit] ? 1 : 0));
            }

            codewords[i] = value;
        }

        return codewords;
    }

    private static byte[] BuildInterleavedCodewords(byte[] dataCodewords, VersionSpec spec)
    {
        var totalBlocks = spec.Group1Blocks + spec.Group2Blocks;
        var dataBlocks = new byte[totalBlocks][];
        var ecBlocks = new byte[totalBlocks][];
        var generator = BuildReedSolomonGenerator(spec.EcCodewordsPerBlock);

        var offset = 0;
        var blockIndex = 0;
        for (var i = 0; i < spec.Group1Blocks; i++)
        {
            var block = new byte[spec.Group1DataCodewords];
            Array.Copy(dataCodewords, offset, block, 0, block.Length);
            offset += block.Length;
            dataBlocks[blockIndex] = block;
            ecBlocks[blockIndex] = ComputeReedSolomonRemainder(block, generator);
            blockIndex++;
        }

        for (var i = 0; i < spec.Group2Blocks; i++)
        {
            var block = new byte[spec.Group2DataCodewords];
            Array.Copy(dataCodewords, offset, block, 0, block.Length);
            offset += block.Length;
            dataBlocks[blockIndex] = block;
            ecBlocks[blockIndex] = ComputeReedSolomonRemainder(block, generator);
            blockIndex++;
        }

        var maxDataLen = Math.Max(spec.Group1DataCodewords, spec.Group2DataCodewords);
        var result = new List<byte>(spec.TotalDataCodewords + (totalBlocks * spec.EcCodewordsPerBlock));

        for (var col = 0; col < maxDataLen; col++)
        {
            for (var b = 0; b < totalBlocks; b++)
            {
                if (col < dataBlocks[b].Length)
                {
                    result.Add(dataBlocks[b][col]);
                }
            }
        }

        for (var col = 0; col < spec.EcCodewordsPerBlock; col++)
        {
            for (var b = 0; b < totalBlocks; b++)
            {
                result.Add(ecBlocks[b][col]);
            }
        }

        return result.ToArray();
    }

    private static byte[] BuildReedSolomonGenerator(int degree)
    {
        var poly = new byte[degree];
        poly[degree - 1] = 1;
        byte root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < degree; j++)
            {
                poly[j] = GfMultiply(poly[j], root);
                if (j + 1 < degree)
                {
                    poly[j] ^= poly[j + 1];
                }
            }

            root = GfMultiply(root, 0x02);
        }

        return poly;
    }

    private static byte[] ComputeReedSolomonRemainder(byte[] data, byte[] generator)
    {
        var remainder = new byte[generator.Length];
        foreach (var b in data)
        {
            var factor = (byte)(b ^ remainder[0]);
            Array.Copy(remainder, 1, remainder, 0, remainder.Length - 1);
            remainder[^1] = 0;
            for (var j = 0; j < generator.Length; j++)
            {
                remainder[j] ^= GfMultiply(generator[j], factor);
            }
        }

        return remainder;
    }

    private static byte GfMultiply(byte x, byte y)
    {
        var z = 0;
        for (var i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }

        return (byte)z;
    }

    private static void DrawFunctionPatterns(bool[,] modules, bool[,] isFunction, VersionSpec spec)
    {
        var size = modules.GetLength(0);

        for (var i = 0; i < size; i++)
        {
            SetFunctionModule(modules, isFunction, 6, i, i % 2 == 0);
            SetFunctionModule(modules, isFunction, i, 6, i % 2 == 0);
        }

        DrawFinderPattern(modules, isFunction, 3, 3);
        DrawFinderPattern(modules, isFunction, size - 4, 3);
        DrawFinderPattern(modules, isFunction, 3, size - 4);

        var centers = spec.AlignmentCenters;
        for (var i = 0; i < centers.Length; i++)
        {
            for (var j = 0; j < centers.Length; j++)
            {
                if ((i == 0 && j == 0)
                    || (i == 0 && j == centers.Length - 1)
                    || (i == centers.Length - 1 && j == 0))
                {
                    continue;
                }

                DrawAlignmentPattern(modules, isFunction, centers[i], centers[j]);
            }
        }

        // Reserve format info areas (actual bits drawn after mask)
        for (var i = 0; i <= 5; i++)
        {
            SetFunctionModule(modules, isFunction, 8, i, false);
            SetFunctionModule(modules, isFunction, i, 8, false);
        }

        SetFunctionModule(modules, isFunction, 8, 7, false);
        SetFunctionModule(modules, isFunction, 8, 8, false);
        SetFunctionModule(modules, isFunction, 7, 8, false);

        for (var i = 0; i < 8; i++)
        {
            SetFunctionModule(modules, isFunction, size - 1 - i, 8, false);
            SetFunctionModule(modules, isFunction, 8, size - 1 - i, false);
        }

        // Dark module
        SetFunctionModule(modules, isFunction, 8, size - 8, true);

        // Version info for Version >= 7
        if (spec.Version >= 7)
        {
            var bits = VersionInfoBits[spec.Version];
            for (var i = 0; i < 18; i++)
            {
                var bit = ((bits >> i) & 1) != 0;
                var a = size - 11 + (i % 3);
                var b = i / 3;
                SetFunctionModule(modules, isFunction, a, b, bit);
                SetFunctionModule(modules, isFunction, b, a, bit);
            }
        }
    }

    private static void DrawFinderPattern(bool[,] modules, bool[,] isFunction, int cx, int cy)
    {
        var size = modules.GetLength(0);
        for (var dy = -4; dy <= 4; dy++)
        {
            for (var dx = -4; dx <= 4; dx++)
            {
                var x = cx + dx;
                var y = cy + dy;
                if (x < 0 || x >= size || y < 0 || y >= size)
                {
                    continue;
                }

                var dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                var dark = dist != 2 && dist != 4;
                SetFunctionModule(modules, isFunction, x, y, dark);
            }
        }
    }

    private static void DrawAlignmentPattern(bool[,] modules, bool[,] isFunction, int cx, int cy)
    {
        for (var dy = -2; dy <= 2; dy++)
        {
            for (var dx = -2; dx <= 2; dx++)
            {
                var dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                SetFunctionModule(modules, isFunction, cx + dx, cy + dy, dist != 1);
            }
        }
    }

    private static void DrawFormatBits(bool[,] modules, int mask)
    {
        var size = modules.GetLength(0);
        var data = FormatInfoLevelL[mask];

        for (var i = 0; i <= 5; i++)
        {
            modules[i, 8] = ((data >> i) & 1) != 0;
        }

        modules[7, 8] = ((data >> 6) & 1) != 0;
        modules[8, 8] = ((data >> 7) & 1) != 0;
        modules[8, 7] = ((data >> 8) & 1) != 0;
        for (var i = 9; i < 15; i++)
        {
            modules[8, 14 - i] = ((data >> i) & 1) != 0;
        }

        for (var i = 0; i < 8; i++)
        {
            modules[8, size - 1 - i] = ((data >> i) & 1) != 0;
        }

        for (var i = 8; i < 15; i++)
        {
            modules[size - 15 + i, 8] = ((data >> i) & 1) != 0;
        }

        modules[size - 8, 8] = true;
    }

    private static void DrawCodewords(bool[,] modules, bool[,] isFunction, byte[] data)
    {
        var size = modules.GetLength(0);
        var bitIndex = 0;
        var totalBits = data.Length * 8;

        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
            {
                right = 5;
            }

            for (var vert = 0; vert < size; vert++)
            {
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    var upward = ((right + 1) & 2) == 0;
                    var y = upward ? size - 1 - vert : vert;
                    if (!isFunction[y, x] && bitIndex < totalBits)
                    {
                        var dark = ((data[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1) != 0;
                        modules[y, x] = dark;
                        bitIndex++;
                    }
                }
            }
        }
    }

    private static void ApplyMask(bool[,] modules, bool[,] isFunction, int mask)
    {
        var size = modules.GetLength(0);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                if (isFunction[y, x])
                {
                    continue;
                }

                var invert = mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => ((x / 3) + (y / 2)) % 2 == 0,
                    5 => ((x * y) % 2) + ((x * y) % 3) == 0,
                    6 => (((x * y) % 2) + ((x * y) % 3)) % 2 == 0,
                    7 => (((x + y) % 2) + ((x * y) % 3)) % 2 == 0,
                    _ => false
                };

                if (invert)
                {
                    modules[y, x] = !modules[y, x];
                }
            }
        }
    }

    private static int ComputePenalty(bool[,] modules)
    {
        var size = modules.GetLength(0);
        var penalty = 0;

        // Horizontal and vertical runs
        for (var y = 0; y < size; y++)
        {
            var runColor = modules[y, 0];
            var runLen = 1;
            for (var x = 1; x < size; x++)
            {
                if (modules[y, x] == runColor)
                {
                    runLen++;
                    if (runLen == 5)
                    {
                        penalty += 3;
                    }
                    else if (runLen > 5)
                    {
                        penalty += 1;
                    }
                }
                else
                {
                    runColor = modules[y, x];
                    runLen = 1;
                }
            }
        }

        for (var x = 0; x < size; x++)
        {
            var runColor = modules[0, x];
            var runLen = 1;
            for (var y = 1; y < size; y++)
            {
                if (modules[y, x] == runColor)
                {
                    runLen++;
                    if (runLen == 5)
                    {
                        penalty += 3;
                    }
                    else if (runLen > 5)
                    {
                        penalty += 1;
                    }
                }
                else
                {
                    runColor = modules[y, x];
                    runLen = 1;
                }
            }
        }

        // 2x2 blocks
        for (var y = 0; y < size - 1; y++)
        {
            for (var x = 0; x < size - 1; x++)
            {
                var c = modules[y, x];
                if (c == modules[y, x + 1] && c == modules[y + 1, x] && c == modules[y + 1, x + 1])
                {
                    penalty += 3;
                }
            }
        }

        return penalty;
    }

    private static void SetFunctionModule(bool[,] modules, bool[,] isFunction, int x, int y, bool dark)
    {
        modules[y, x] = dark;
        isFunction[y, x] = true;
    }

    private static void AppendBits(List<bool> buffer, int value, int bitLength)
    {
        for (var i = bitLength - 1; i >= 0; i--)
        {
            buffer.Add(((value >> i) & 1) != 0);
        }
    }
}
