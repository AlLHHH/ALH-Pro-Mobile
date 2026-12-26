#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ALHProMobile.Services;

/// <summary>
/// 纯 C# 端侧 ncnn(.param/.bin) → TFLite FlatBuffer("TFL3", schema v3, NHWC) 静态形状转换器。
/// 零外部依赖，覆盖全部 8 款内置超分模型（18 份图）：
/// - 全部布局转为 NHWC，权重 OIHW→OHWI；
/// - PReLU 展开为 ReLU + Mul 精确等价图；
/// - PixelShuffle(CRD) 仅用 ≤4D Reshape+Transpose 实现（单消费无激活前驱 Conv 自动权重预重排为 DCR）；
/// - Bicubic Interp(0=3) 按 Keys Cubic(a=-0.75, half_pixel, edge-clamp) 精确分解为可分离 1D 卷积；
/// 面向联发科天玑 LiteRT(NeuroPilot)、Google Tensor LiteRT(EdgeTPU) 全 NPU 原生加速。
/// </summary>
public static class NcnnToTfliteConverter
{
    private const uint Fp16Tag = 0x01306B47u;

    // TFLite TensorType
    private const byte TypeFloat32 = 0;
    private const byte TypeInt32 = 2;

    // TFLite Padding
    private const byte PadSame = 0;
    private const byte PadValid = 1;

    // TFLite ActivationFunctionType
    private const byte ActNone = 0;
    private const byte ActRelu = 1;

    // TFLite BuiltinOperator (from schema.fbs)
    private const int OpAdd = 0;
    private const int OpConcatenation = 2;
    private const int OpConv2D = 3;
    private const int OpDepthwiseConv2D = 4;
    private const int OpLogistic = 14;
    private const int OpMul = 18;
    private const int OpRelu = 19;
    private const int OpReshape = 22;
    private const int OpResizeBilinear = 23;
    private const int OpPad = 34;
    private const int OpTranspose = 39;
    private const int OpMean = 40;
    private const int OpSub = 41;
    private const int OpDiv = 42;
    private const int OpStridedSlice = 45;
    private const int OpMaximum = 55;
    private const int OpMinimum = 57;
    private const int OpTransposeConv = 67;
    private const int OpResizeNearestNeighbor = 97;
    private const int OpLeakyRelu = 98;

    // TFLite BuiltinOptions union discriminator (1-based in FlatBuffers; 0 = NONE)
    private const byte OptNone = 0;
    private const byte OptConv2D = 1;
    private const byte OptDepthwiseConv2D = 2;
    private const byte OptConcatenation = 10;
    private const byte OptAdd = 11;
    private const byte OptResizeBilinear = 15;
    private const byte OptReshape = 17;
    private const byte OptMul = 21;
    private const byte OptPad = 22;
    private const byte OptTranspose = 26;
    private const byte OptReducer = 27;
    private const byte OptSub = 28;
    private const byte OptDiv = 29;
    private const byte OptStridedSlice = 32;
    private const byte OptMaximumMinimum = 39;
    private const byte OptTransposeConv = 49;
    private const byte OptResizeNearestNeighbor = 74;
    private const byte OptLeakyRelu = 75;

    private readonly record struct Shape3(int C, int H, int W);

    private sealed class TensorDef
    {
        public int[] Shape { get; }
        public byte Type { get; }
        public int BufferIndex { get; }
        public string Name { get; }

        public TensorDef(int[] shape, byte type, int bufferIndex, string name)
        {
            Shape = shape;
            Type = type;
            BufferIndex = bufferIndex;
            Name = name;
        }
    }

    private sealed class OpDef
    {
        public int Opcode { get; }
        public int[] Inputs { get; }
        public int[] Outputs { get; }
        public byte OptionsType { get; }
        public Func<FbBuilder, int>? BuildOptions { get; }

        public OpDef(int opcode, int[] inputs, int[] outputs, byte optionsType = OptNone, Func<FbBuilder, int>? buildOptions = null)
        {
            Opcode = opcode;
            Inputs = inputs;
            Outputs = outputs;
            OptionsType = optionsType;
            BuildOptions = buildOptions;
        }
    }

    private sealed class ConvInfo
    {
        public int TensorId;
        public int OpIndex;
        public float[] WeightsOihw = Array.Empty<float>();
        public float[]? Bias;
        public int OutC;
        public int InC;
        public int Kh;
        public int Kw;
        public int Group;
        public int Sw;
        public int Sh;
        public int Dw;
        public int Dh;
        public int Pl;
        public int Pt;
        public int Pr;
        public int Pb;
        public int ActType;
        public int WeightTensorId;
        public int BiasTensorId = -1;
    }

    public static void ConvertToFile(
        string paramPath,
        string binPath,
        int inputWidth,
        int inputHeight,
        string outputTflitePath,
        out int outputWidth,
        out int outputHeight,
        out int outputChannels)
    {
        byte[] bytes = Convert(paramPath, binPath, inputWidth, inputHeight, out outputWidth, out outputHeight, out outputChannels);
        string? dir = Path.GetDirectoryName(outputTflitePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        string tmp = outputTflitePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, outputTflitePath, overwrite: true);
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
        }
    }

    public static byte[] Convert(
        string paramPath,
        string binPath,
        int inputWidth,
        int inputHeight,
        out int outputWidth,
        out int outputHeight,
        out int outputChannels)
    {
        if (inputWidth <= 0 || inputHeight <= 0 || inputWidth > int.MaxValue / 3 / inputHeight)
            throw new ArgumentOutOfRangeException(nameof(inputWidth), "输入尺寸必须为正整数");
        if (!File.Exists(paramPath))
            throw new FileNotFoundException("找不到 ncnn param 文件", paramPath);
        if (!File.Exists(binPath))
            throw new FileNotFoundException("找不到 ncnn bin 文件", binPath);

        string[] lines = File.ReadAllLines(paramPath, Encoding.UTF8)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToArray();
        if (lines.Length < 3 || lines[0] != "7767517")
            throw new InvalidDataException($"不支持的 ncnn param 头: {paramPath}");

        // Pre-count blob references across non-Input/non-Split lines to know single-consumer Conv->PixelShuffle fusion.
        var refCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var parsedLines = new List<(string op, string name, string[] bottoms, string[] tops, Dictionary<int, string> p)>();
        var rawAlias = new Dictionary<string, string>(StringComparer.Ordinal);
        string RawResolve(string b) => rawAlias.TryGetValue(b, out string? m) ? m : b;

        for (int lineIdx = 2; lineIdx < lines.Length; lineIdx++)
        {
            string[] parts = lines[lineIdx].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4)
                throw new InvalidDataException($"ncnn param 第 {lineIdx + 1} 行不完整");
            string op = parts[0];
            string layerName = parts[1];
            int bottomCount = int.Parse(parts[2], CultureInfo.InvariantCulture);
            int topCount = int.Parse(parts[3], CultureInfo.InvariantCulture);
            if (bottomCount < 0 || topCount < 0 || 4L + bottomCount + topCount > parts.Length)
                throw new InvalidDataException($"ncnn param 行格式错误: {lines[lineIdx]}");
            string[] bottoms = new string[bottomCount];
            for (int i = 0; i < bottomCount; i++) bottoms[i] = parts[4 + i];
            string[] tops = new string[topCount];
            for (int i = 0; i < topCount; i++) tops[i] = parts[4 + bottomCount + i];
            var p = new Dictionary<int, string>();
            for (int i = 4 + bottomCount + topCount; i < parts.Length; i++)
            {
                int eq = parts[i].IndexOf('=');
                if (eq > 0 && int.TryParse(parts[i].AsSpan(0, eq), NumberStyles.Integer, CultureInfo.InvariantCulture, out int key))
                    p[key] = parts[i][(eq + 1)..];
            }
            if (op == "Split")
            {
                string src = RawResolve(bottoms[0]);
                foreach (string t in tops) rawAlias[t] = src;
            }
            else
            {
                foreach (string b in bottoms)
                {
                    string r = RawResolve(b);
                    refCounts[r] = refCounts.GetValueOrDefault(r) + 1;
                }
            }
            parsedLines.Add((op, layerName, bottoms, tops, p));
        }

        using var binStream = new FileStream(binPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = new BinaryReader(binStream);

        var buffers = new List<byte[]> { Array.Empty<byte>() }; // buffer[0] sentinel empty
        var tensors = new List<TensorDef>();
        var ops = new List<OpDef>();
        var blobToTensor = new Dictionary<string, int>(StringComparer.Ordinal);
        var blobToShape = new Dictionary<string, Shape3>(StringComparer.Ordinal);
        var convByTensor = new Dictionary<int, ConvInfo>();
        var consumedTensors = new HashSet<int>();
        var producedOrder = new List<int>();
        int inputTensorId = -1;

        int AddTensor(int[] shape, byte type, byte[]? data, string name)
        {
            int bufIdx = 0;
            if (data != null)
            {
                bufIdx = buffers.Count;
                buffers.Add(data);
            }
            int id = tensors.Count;
            tensors.Add(new TensorDef(shape, type, bufIdx, name));
            return id;
        }

        int AddFloatConst(float[] values, int[] shape, string name)
        {
            byte[] raw = new byte[checked(values.Length * 4)];
            Buffer.BlockCopy(values, 0, raw, 0, raw.Length);
            return AddTensor(shape, TypeFloat32, raw, name);
        }

        int AddInt32Const(int[] values, int[] shape, string name)
        {
            byte[] raw = new byte[checked(values.Length * 4)];
            Buffer.BlockCopy(values, 0, raw, 0, raw.Length);
            return AddTensor(shape, TypeInt32, raw, name);
        }

        int AddIntermediate(int[] shape, string name, byte type = TypeFloat32)
        {
            int id = AddTensor(shape, type, null, name);
            producedOrder.Add(id);
            return id;
        }

        void MarkConsumed(int id)
        {
            if (id >= 0) consumedTensors.Add(id);
        }

        int ResolveId(string blob)
        {
            if (!blobToTensor.TryGetValue(blob, out int id))
                throw new InvalidDataException($"找不到张量: {blob}");
            return id;
        }

        Shape3 ResolveShape(string blob)
        {
            if (!blobToShape.TryGetValue(blob, out Shape3 s))
                throw new InvalidDataException($"找不到张量形状: {blob}");
            return s;
        }

        int EmitPad(int srcId, int[] srcNhwc, int pt, int pb, int pl, int pr, string name)
        {
            int paddingsId = AddInt32Const(new[] { 0, 0, pt, pb, pl, pr, 0, 0 }, new[] { 4, 2 }, name + "_pads");
            int[] outShape = { srcNhwc[0], srcNhwc[1] + pt + pb, srcNhwc[2] + pl + pr, srcNhwc[3] };
            int outId = AddIntermediate(outShape, name);
            MarkConsumed(srcId);
            ops.Add(new OpDef(OpPad, new[] { srcId, paddingsId }, new[] { outId }, OptPad, fb => BuildEmptyTable(fb)));
            return outId;
        }

        int EmitReshape(int srcId, int[] newShape, string name)
        {
            int shapeId = AddInt32Const(newShape, new[] { newShape.Length }, name + "_shape");
            int outId = AddIntermediate(newShape, name);
            MarkConsumed(srcId);
            ops.Add(new OpDef(OpReshape, new[] { srcId, shapeId }, new[] { outId }, OptReshape, fb => BuildReshapeOptions(fb, newShape)));
            return outId;
        }

        int EmitTranspose(int srcId, int[] srcShape, int[] perm, string name)
        {
            int[] outShape = new int[perm.Length];
            for (int i = 0; i < perm.Length; i++) outShape[i] = srcShape[perm[i]];
            int permId = AddInt32Const(perm, new[] { perm.Length }, name + "_perm");
            int outId = AddIntermediate(outShape, name);
            MarkConsumed(srcId);
            ops.Add(new OpDef(OpTranspose, new[] { srcId, permId }, new[] { outId }, OptTranspose, fb => BuildEmptyTable(fb)));
            return outId;
        }

        int EmitStridedSlice(int srcId, int[] srcShape, int[] begin, int[] end, string name)
        {
            int rank = srcShape.Length;
            int[] strides = new int[rank];
            int[] outShape = new int[rank];
            for (int i = 0; i < rank; i++)
            {
                strides[i] = 1;
                outShape[i] = end[i] - begin[i];
            }
            int beginId = AddInt32Const(begin, new[] { rank }, name + "_begin");
            int endId = AddInt32Const(end, new[] { rank }, name + "_end");
            int strideId = AddInt32Const(strides, new[] { rank }, name + "_stride");
            int outId = AddIntermediate(outShape, name);
            MarkConsumed(srcId);
            ops.Add(new OpDef(OpStridedSlice, new[] { srcId, beginId, endId, strideId }, new[] { outId },
                OptStridedSlice, fb => BuildStridedSliceOptions(fb, 0, 0, 0, 0, 0)));
            return outId;
        }

        int EmitConcat(int[] srcIds, int[] outShape, int axis, string name)
        {
            if (srcIds.Length == 1) return srcIds[0];
            int outId = AddIntermediate(outShape, name);
            foreach (int id in srcIds) MarkConsumed(id);
            ops.Add(new OpDef(OpConcatenation, srcIds, new[] { outId },
                OptConcatenation, fb => BuildConcatOptions(fb, axis)));
            return outId;
        }

        int EmitConv2D(int srcId, int[] inShape, float[] wOhwi, int outC, int kh, int kw, int inC,
            float[]? bias, int sh, int sw, int dh, int dw, byte padding, byte fusedAct, string name)
        {
            int wId = AddFloatConst(wOhwi, new[] { outC, kh, kw, inC }, name + "_w");
            // TFLite CONV_2D requires a 3rd bias input tensor.
            int bId = AddFloatConst(bias ?? new float[outC], new[] { outC }, name + "_b");
            int outH = padding == PadSame
                ? (inShape[1] + sh - 1) / sh
                : (inShape[1] - ((kh - 1) * dh + 1)) / sh + 1;
            int outW = padding == PadSame
                ? (inShape[2] + sw - 1) / sw
                : (inShape[2] - ((kw - 1) * dw + 1)) / sw + 1;
            int outId = AddIntermediate(new[] { 1, outH, outW, outC }, name);
            MarkConsumed(srcId);
            ops.Add(new OpDef(OpConv2D, new[] { srcId, wId, bId }, new[] { outId },
                OptConv2D, fb => BuildConv2DOptions(fb, padding, sw, sh, fusedAct, dw, dh)));
            return outId;
        }

        int EmitBinaryOp(int opcode, byte optType, int aId, int bId, int[] outShape, string name)
        {
            int outId = AddIntermediate(outShape, name);
            MarkConsumed(aId);
            MarkConsumed(bId);
            ops.Add(new OpDef(opcode, new[] { aId, bId }, new[] { outId }, optType, fb =>
            {
                if (optType == OptAdd || optType == OptSub) return BuildAddSubOptions(fb, ActNone);
                if (optType == OptMul || optType == OptDiv) return BuildMulDivOptions(fb, ActNone);
                return BuildEmptyTable(fb);
            }));
            return outId;
        }

        int EmitRelu(int srcId, int[] shape, string name)
        {
            int outId = AddIntermediate(shape, name);
            MarkConsumed(srcId);
            ops.Add(new OpDef(OpRelu, new[] { srcId }, new[] { outId }, OptNone, null));
            return outId;
        }

        int EmitLogistic(int srcId, int[] shape, string name)
        {
            int outId = AddIntermediate(shape, name);
            MarkConsumed(srcId);
            ops.Add(new OpDef(OpLogistic, new[] { srcId }, new[] { outId }, OptNone, null));
            return outId;
        }

        int ApplyActivation(int srcId, int actType, float[]? actParams, int[] shape, string hint)
        {
            switch (actType)
            {
                case 0:
                    return srcId;
                case 1:
                    return EmitRelu(srcId, shape, hint + "_relu");
                case 2:
                {
                    float slope = (actParams != null && actParams.Length > 0) ? actParams[0] : 0f;
                    int outId = AddIntermediate(shape, hint + "_lrelu");
                    MarkConsumed(srcId);
                    ops.Add(new OpDef(OpLeakyRelu, new[] { srcId }, new[] { outId }, OptLeakyRelu, fb => BuildLeakyReluOptions(fb, slope)));
                    return outId;
                }
                case 4:
                    return EmitLogistic(srcId, shape, hint + "_sig");
                default:
                    throw new NotSupportedException($"不支持的 ncnn 激活类型: {actType} ({hint})");
            }
        }

        int EmitEdgePad1D(int srcId, int[] shape, int axis, int padBefore, int padAfter, string name)
        {
            // axis: 1 = H, 2 = W
            int len = shape[axis];
            var pieces = new List<int>();
            if (padBefore > 0)
            {
                int[] begin = { 0, 0, 0, 0 };
                int[] end = { shape[0], shape[1], shape[2], shape[3] };
                end[axis] = 1;
                int first = EmitStridedSlice(srcId, shape, begin, end, name + "_first");
                for (int i = 0; i < padBefore; i++) pieces.Add(first);
            }
            pieces.Add(srcId);
            if (padAfter > 0)
            {
                int[] begin = { 0, 0, 0, 0 };
                int[] end = { shape[0], shape[1], shape[2], shape[3] };
                begin[axis] = len - 1;
                int last = EmitStridedSlice(srcId, shape, begin, end, name + "_last");
                for (int i = 0; i < padAfter; i++) pieces.Add(last);
            }
            int[] outShape = (int[])shape.Clone();
            outShape[axis] += padBefore + padAfter;
            return EmitConcat(pieces.ToArray(), outShape, axis, name + "_cat");
        }

        int EmitBicubicSeparable(int srcId, int inH, int inW, int c, int outH, int outW, string name)
        {
            // Exact Keys cubic (a = -0.75, half_pixel, edge-clamp) implemented via 1D separable CONV_2D + <=4D reshape/transpose.
            float hScale = (float)outH / inH;
            float wScale = (float)outW / inW;

            int curId = srcId;
            int curH = inH;
            int curW = inW;

            if (outW != inW)
            {
                curId = EmitBicubic1D(curId, curH, curW, c, outW, wScale, horizontal: true, name + "_bic_w");
                curW = outW;
            }
            if (outH != inH)
            {
                curId = EmitBicubic1D(curId, curH, curW, c, outH, hScale, horizontal: false, name + "_bic_h");
                curH = outH;
            }
            return curId;
        }

        int EmitBicubic1D(int srcId, int h, int w, int c, int outLen, float scale, bool horizontal, string name)
        {
            int inLen = horizontal ? w : h;
            int strideIn, outPerStep, padBefore, padAfter, kSize;

            if (MathF.Abs(scale - 2f) < 1e-4f && outLen == inLen * 2)
            {
                strideIn = 1;
                outPerStep = 2;
                padBefore = 2;
                padAfter = 2;
                kSize = 5;
            }
            else if (MathF.Abs(scale - 4f) < 1e-4f && outLen == inLen * 4)
            {
                strideIn = 1;
                outPerStep = 4;
                padBefore = 2;
                padAfter = 2;
                kSize = 5;
            }
            else if (MathF.Abs(scale - 0.5f) < 1e-4f && outLen * 2 == inLen)
            {
                strideIn = 2;
                outPerStep = 1;
                padBefore = 1;
                padAfter = 2;
                kSize = 4;
            }
            else if (MathF.Abs(scale - 0.75f) < 1e-4f && inLen % 4 == 0 && outLen == (inLen / 4) * 3)
            {
                strideIn = 4;
                outPerStep = 3;
                padBefore = 1;
                padAfter = 1;
                kSize = 6;
            }
            else
            {
                throw new NotSupportedException($"暂不支持的 Bicubic 倍率: {inLen} -> {outLen} (scale={scale}) ({name})");
            }

            // Build 1D kernel matrix [outPerStep, kSize]
            float[,] kernels = new float[outPerStep, kSize];
            for (int p = 0; p < outPerStep; p++)
            {
                float inCoord = (p + 0.5f) / scale - 0.5f;
                int baseIdx = (int)MathF.Floor(inCoord);
                float frac = inCoord - baseIdx;
                float[] w4 = CubicKeysWeights(frac, -0.75f);
                // Padded window starts at offset (-padBefore) relative to strideIn*0.
                for (int t = 0; t < 4; t++)
                {
                    int winIdx = (baseIdx - 1 + t) + padBefore;
                    if (winIdx < 0 || winIdx >= kSize)
                        throw new InvalidOperationException($"Bicubic 窗口索引越界: winIdx={winIdx}, kSize={kSize}, scale={scale}");
                    kernels[p, winIdx] = w4[t];
                }
            }

            int[] curShape = { 1, h, w, c };
            int paddedId = EmitEdgePad1D(srcId, curShape, horizontal ? 2 : 1, padBefore, padAfter, name + "_ep");
            int paddedH = horizontal ? h : h + padBefore + padAfter;
            int paddedW = horizontal ? w + padBefore + padAfter : w;

            int kh = horizontal ? 1 : kSize;
            int kw = horizontal ? kSize : 1;
            int sh = horizontal ? 1 : strideIn;
            int sw = horizontal ? strideIn : 1;
            int outC = outPerStep * c;

            // Standard CONV_2D OHWI weight: [outC, kH, kW, inC], diagonal across input channels.
            float[] weights = new float[checked(outC * kh * kw * c)];
            for (int p = 0; p < outPerStep; p++)
            {
                for (int ch = 0; ch < c; ch++)
                {
                    int o = p * c + ch;
                    for (int k = 0; k < kSize; k++)
                    {
                        int idx = (o * kSize + k) * c + ch;
                        weights[idx] = kernels[p, k];
                    }
                }
            }

            int steps = inLen / strideIn;
            int convOutId = EmitConv2D(paddedId, new[] { 1, paddedH, paddedW, c }, weights, outC, kh, kw, c,
                null, sh, sw, 1, 1, PadValid, ActNone, name + "_conv");

            if (outPerStep == 1)
            {
                return convOutId;
            }
            if (horizontal)
            {
                // [1, h, steps, outPerStep * c] is already contiguous as [1, h, steps * outPerStep, c]
                return EmitReshape(convOutId, new[] { 1, h, outLen, c }, name + "_unfold_w");
            }
            // Vertical: [1, steps, w, outPerStep * c] -> [steps, w, outPerStep, c] -> [steps, outPerStep, w, c] -> [1, outLen, w, c]
            int r1 = EmitReshape(convOutId, new[] { steps, w, outPerStep, c }, name + "_r1");
            int tr = EmitTranspose(r1, new[] { steps, w, outPerStep, c }, new[] { 0, 2, 1, 3 }, name + "_tr");
            return EmitReshape(tr, new[] { 1, outLen, w, c }, name + "_unfold_h");
        }

        foreach (var (op, layerName, bottoms, tops, p) in parsedLines)
        {
            switch (op)
            {
                case "Input":
                {
                    if (tops.Length != 1) throw new NotSupportedException("仅支持单输出 Input 层");
                    inputTensorId = AddTensor(new[] { 1, inputHeight, inputWidth, 3 }, TypeFloat32, null, tops[0]);
                    blobToTensor[tops[0]] = inputTensorId;
                    blobToShape[tops[0]] = new Shape3(3, inputHeight, inputWidth);
                    break;
                }
                case "Split":
                {
                    int srcId = ResolveId(bottoms[0]);
                    Shape3 s = ResolveShape(bottoms[0]);
                    foreach (string t in tops)
                    {
                        blobToTensor[t] = srcId;
                        blobToShape[t] = s;
                    }
                    break;
                }
                case "MemoryData":
                {
                    int w = GetInt(p, 0, 1);
                    int h = GetInt(p, 1, 1);
                    int c = GetInt(p, 2, 1);
                    float[] nchw = ReadRawFloats(reader, checked(w * h * c));
                    float[] nhwc = TransposeChwToHwc(nchw, c, h, w);
                    int id = AddFloatConst(nhwc, new[] { 1, h, w, c }, tops[0]);
                    blobToTensor[tops[0]] = id;
                    blobToShape[tops[0]] = new Shape3(c, h, w);
                    break;
                }
                case "Convolution":
                {
                    int srcId = ResolveId(bottoms[0]);
                    Shape3 inS = ResolveShape(bottoms[0]);
                    int outC = GetInt(p, 0, 0);
                    int kw = GetInt(p, 1, 1);
                    int kh = GetInt(p, 11, kw);
                    int dw = GetInt(p, 2, 1);
                    int dh = GetInt(p, 12, dw);
                    int sw = GetInt(p, 3, 1);
                    int sh = GetInt(p, 13, sw);
                    int pl = GetInt(p, 4, 0);
                    int pt = GetInt(p, 14, pl);
                    int pr = GetInt(p, 15, pl);
                    int pb = GetInt(p, 16, pt);
                    int biasTerm = GetInt(p, 5, 0);
                    int weightSize = GetInt(p, 6, 0);
                    int group = GetInt(p, 7, 1);
                    int actType = GetInt(p, 9, 0);
                    float[]? actParams = GetFloatArray(p, -23310);

                    int inC = inS.C;
                    int expectedW = checked(outC * (inC / group) * kh * kw);
                    if (weightSize > 0 && weightSize != expectedW)
                        throw new InvalidDataException($"Convolution {layerName} 权重元素数不匹配: param={weightSize}, shape={expectedW}");

                    float[] wOihw = ReadTaggedFloats(reader, weightSize > 0 ? weightSize : expectedW);
                    float[]? bias = biasTerm == 1 ? ReadRawFloats(reader, outC) : null;

                    int effKh = (kh - 1) * dh + 1;
                    int effKw = (kw - 1) * dw + 1;
                    int outH = (inS.H + pt + pb - effKh) / sh + 1;
                    int outW = (inS.W + pl + pr - effKw) / sw + 1;
                    Shape3 outS = new(outC, outH, outW);

                    int curSrcId = srcId;
                    int curInH = inS.H;
                    int curInW = inS.W;
                    byte padMode = ChoosePadding(inS.H, inS.W, effKh, effKw, sh, sw, pt, pb, pl, pr, outH, outW);
                    if (padMode == 255)
                    {
                        curSrcId = EmitPad(srcId, new[] { 1, inS.H, inS.W, inC }, pt, pb, pl, pr, layerName + "_pad");
                        curInH += pt + pb;
                        curInW += pl + pr;
                        padMode = PadValid;
                    }

                    byte fusedAct = actType == 1 ? ActRelu : ActNone;
                    int wId, bId = -1;
                    int outId;
                    int opIndex = ops.Count;
                    if (group == 1)
                    {
                        float[] wOhwi = TransposeOihwToOhwi(wOihw, outC, inC, kh, kw);
                        wId = AddFloatConst(wOhwi, new[] { outC, kh, kw, inC }, layerName + "_w");
                        bId = AddFloatConst(bias ?? new float[outC], new[] { outC }, layerName + "_b");
                        outId = AddIntermediate(new[] { 1, outH, outW, outC }, layerName);
                        MarkConsumed(curSrcId);
                        ops.Add(new OpDef(OpConv2D, new[] { curSrcId, wId, bId }, new[] { outId },
                            OptConv2D, fb => BuildConv2DOptions(fb, padMode, sw, sh, fusedAct, dw, dh)));
                    }
                    else if (group == inC && outC == inC)
                    {
                        // Depthwise conv weight layout in TFLite: [1, kH, kW, outC]
                        float[] wDw = TransposeOihwToOhwi(wOihw, outC, 1, kh, kw);
                        float[] wTfl = new float[wDw.Length];
                        for (int o = 0; o < outC; o++)
                            for (int y = 0; y < kh; y++)
                                for (int x = 0; x < kw; x++)
                                    wTfl[(y * kw + x) * outC + o] = wDw[(o * kh + y) * kw + x];
                        wId = AddFloatConst(wTfl, new[] { 1, kh, kw, outC }, layerName + "_dw");
                        bId = AddFloatConst(bias ?? new float[outC], new[] { outC }, layerName + "_b");
                        outId = AddIntermediate(new[] { 1, outH, outW, outC }, layerName);
                        MarkConsumed(curSrcId);
                        ops.Add(new OpDef(OpDepthwiseConv2D, new[] { curSrcId, wId, bId }, new[] { outId },
                            OptDepthwiseConv2D, fb => BuildDepthwiseConv2DOptions(fb, padMode, sw, sh, 1, fusedAct, dw, dh)));
                    }
                    else
                    {
                        throw new NotSupportedException($"暂不支持的 grouped Convolution: group={group}, inC={inC}, outC={outC} ({layerName})");
                    }

                    if (actType == 0 && group == 1)
                    {
                        convByTensor[outId] = new ConvInfo
                        {
                            TensorId = outId,
                            OpIndex = opIndex,
                            WeightsOihw = wOihw,
                            Bias = bias,
                            OutC = outC,
                            InC = inC,
                            Kh = kh,
                            Kw = kw,
                            Group = group,
                            Sw = sw,
                            Sh = sh,
                            Dw = dw,
                            Dh = dh,
                            Pl = pl,
                            Pt = pt,
                            Pr = pr,
                            Pb = pb,
                            ActType = actType,
                            WeightTensorId = wId,
                            BiasTensorId = bId
                        };
                    }

                    if (actType != 0 && actType != 1)
                    {
                        outId = ApplyActivation(outId, actType, actParams, new[] { 1, outH, outW, outC }, layerName);
                    }

                    blobToTensor[tops[0]] = outId;
                    blobToShape[tops[0]] = outS;
                    break;
                }
                case "Deconvolution":
                {
                    int srcId = ResolveId(bottoms[0]);
                    Shape3 inS = ResolveShape(bottoms[0]);
                    int outC = GetInt(p, 0, 0);
                    int kw = GetInt(p, 1, 1);
                    int kh = GetInt(p, 11, kw);
                    int dw = GetInt(p, 2, 1);
                    int dh = GetInt(p, 12, dw);
                    int sw = GetInt(p, 3, 1);
                    int sh = GetInt(p, 13, sw);
                    int pl = GetInt(p, 4, 0);
                    int pt = GetInt(p, 14, pl);
                    int pr = GetInt(p, 15, pl);
                    int pb = GetInt(p, 16, pt);
                    int biasTerm = GetInt(p, 5, 0);
                    int weightSize = GetInt(p, 6, 0);
                    int actType = GetInt(p, 9, 0);
                    float[]? actParams = GetFloatArray(p, -23310);

                    if (dw != 1 || dh != 1)
                        throw new NotSupportedException($"TFLite TRANSPOSE_CONV 不支持 dilation != 1 ({layerName})");

                    int inC = inS.C;
                    int expectedW = checked(outC * inC * kh * kw);
                    if (weightSize > 0 && weightSize != expectedW)
                        throw new InvalidDataException($"Deconvolution {layerName} 权重元素数不匹配: param={weightSize}, shape={expectedW}");

                    // ncnn stores Deconvolution weights as [outC, inC, kH, kW]; TFLite TRANSPOSE_CONV expects OHWI [outC, kH, kW, inC].
                    float[] wOihw = ReadTaggedFloats(reader, weightSize > 0 ? weightSize : expectedW);
                    float[] wOhwi = TransposeOihwToOhwi(wOihw, outC, inC, kh, kw);
                    float[]? bias = biasTerm == 1 ? ReadRawFloats(reader, outC) : null;

                    int rawOutH = (inS.H - 1) * sh + kh;
                    int rawOutW = (inS.W - 1) * sw + kw;
                    int outH = rawOutH - pt - pb;
                    int outW = rawOutW - pl - pr;
                    if (outH <= 0 || outW <= 0)
                        throw new InvalidDataException($"Deconvolution {layerName} 输出尺寸非法: {outH}x{outW}");

                    int shapeId = AddInt32Const(new[] { 1, rawOutH, rawOutW, outC }, new[] { 4 }, layerName + "_out_shape");
                    int wId = AddFloatConst(wOhwi, new[] { outC, kh, kw, inC }, layerName + "_w");
                    int bId = bias != null ? AddFloatConst(bias, new[] { outC }, layerName + "_b") : -1;
                    int outId = AddIntermediate(new[] { 1, rawOutH, rawOutW, outC }, layerName);
                    MarkConsumed(srcId);
                    int[] inputs = bId >= 0 ? new[] { shapeId, wId, srcId, bId } : new[] { shapeId, wId, srcId };
                    ops.Add(new OpDef(OpTransposeConv, inputs, new[] { outId },
                        OptTransposeConv, fb => BuildTransposeConvOptions(fb, PadValid, sw, sh, ActNone)));

                    if (pt > 0 || pb > 0 || pl > 0 || pr > 0)
                    {
                        outId = EmitStridedSlice(outId, new[] { 1, rawOutH, rawOutW, outC },
                            new[] { 0, pt, pl, 0 },
                            new[] { 1, pt + outH, pl + outW, outC },
                            layerName + "_crop");
                    }

                    if (actType != 0)
                    {
                        outId = ApplyActivation(outId, actType, actParams, new[] { 1, outH, outW, outC }, layerName);
                    }
                    blobToTensor[tops[0]] = outId;
                    blobToShape[tops[0]] = new Shape3(outC, outH, outW);
                    break;
                }
                case "PReLU":
                {
                    int srcId = ResolveId(bottoms[0]);
                    Shape3 inS = ResolveShape(bottoms[0]);
                    int numSlope = GetInt(p, 0, inS.C);
                    float[] slopes = ReadRawFloats(reader, numSlope);
                    float[] negSlopes = new float[slopes.Length];
                    for (int i = 0; i < slopes.Length; i++) negSlopes[i] = -slopes[i];
                    int[] shape = { 1, inS.H, inS.W, inS.C };
                    int[] alphaShape = numSlope == 1 ? new[] { 1 } : new[] { 1, 1, 1, numSlope };

                    // PReLU(x) = ReLU(x) + (-alpha) * ReLU(-x)  — universally supported on all NPUs
                    int pos = EmitRelu(srcId, shape, layerName + "_pos");
                    int negOne = AddFloatConst(new[] { -1f }, new[] { 1 }, layerName + "_neg1");
                    int negX = EmitBinaryOp(OpMul, OptMul, srcId, negOne, shape, layerName + "_negx");
                    int negRelu = EmitRelu(negX, shape, layerName + "_negrelu");
                    int negAlpha = AddFloatConst(negSlopes, alphaShape, layerName + "_nalpha");
                    int scaledNeg = EmitBinaryOp(OpMul, OptMul, negRelu, negAlpha, shape, layerName + "_sneg");
                    int outId = EmitBinaryOp(OpAdd, OptAdd, pos, scaledNeg, shape, layerName);
                    blobToTensor[tops[0]] = outId;
                    blobToShape[tops[0]] = inS;
                    break;
                }
                case "BinaryOp":
                {
                    int opType = GetInt(p, 0, 0);
                    int withScalar = GetInt(p, 1, 0);
                    (int opcode, byte optType) = opType switch
                    {
                        0 => (OpAdd, OptAdd),
                        1 => (OpSub, OptSub),
                        2 => (OpMul, OptMul),
                        3 => (OpDiv, OptDiv),
                        _ => throw new NotSupportedException($"不支持的 BinaryOp 类型: {opType} ({layerName})")
                    };
                    int aId = ResolveId(bottoms[0]);
                    Shape3 sA = ResolveShape(bottoms[0]);
                    int bId;
                    Shape3 sB;
                    if (withScalar == 1)
                    {
                        float scalar = GetFloat(p, 2, 0f);
                        bId = AddFloatConst(new[] { scalar }, new[] { 1 }, layerName + "_s");
                        sB = new Shape3(1, 1, 1);
                    }
                    else
                    {
                        bId = ResolveId(bottoms[1]);
                        sB = ResolveShape(bottoms[1]);
                    }
                    Shape3 outS = new(Math.Max(sA.C, sB.C), Math.Max(sA.H, sB.H), Math.Max(sA.W, sB.W));
                    int outId = EmitBinaryOp(opcode, optType, aId, bId, new[] { 1, outS.H, outS.W, outS.C }, layerName);
                    blobToTensor[tops[0]] = outId;
                    blobToShape[tops[0]] = outS;
                    break;
                }
                case "Clip":
                {
                    int srcId = ResolveId(bottoms[0]);
                    Shape3 inS = ResolveShape(bottoms[0]);
                    float minV = GetFloat(p, 0, float.MinValue);
                    float maxV = GetFloat(p, 1, float.MaxValue);
                    int[] shape = { 1, inS.H, inS.W, inS.C };
                    int lo = AddFloatConst(new[] { minV }, new[] { 1 }, layerName + "_lo");
                    int hi = AddFloatConst(new[] { maxV }, new[] { 1 }, layerName + "_hi");
                    int t1 = EmitBinaryOp(OpMaximum, OptMaximumMinimum, srcId, lo, shape, layerName + "_max");
                    int outId = EmitBinaryOp(OpMinimum, OptMaximumMinimum, t1, hi, shape, layerName);
                    blobToTensor[tops[0]] = outId;
                    blobToShape[tops[0]] = inS;
                    break;
                }
                case "Sigmoid":
                {
                    int srcId = ResolveId(bottoms[0]);
                    Shape3 inS = ResolveShape(bottoms[0]);
                    int outId = EmitLogistic(srcId, new[] { 1, inS.H, inS.W, inS.C }, layerName);
                    blobToTensor[tops[0]] = outId;
                    blobToShape[tops[0]] = inS;
                    break;
                }
                case "Swish":
                {
                    int srcId = ResolveId(bottoms[0]);
                    Shape3 inS = ResolveShape(bottoms[0]);
                    int[] shape = { 1, inS.H, inS.W, inS.C };
                    int sig = EmitLogistic(srcId, shape, layerName + "_sig");
                    int outId = EmitBinaryOp(OpMul, OptMul, srcId, sig, shape, layerName);
                    blobToTensor[tops[0]] = outId;
                    blobToShape[tops[0]] = inS;
                    break;
                }
                case "Concat":
                {
                    int ncnnAxis = GetInt(p, 0, 0);
                    // ncnn 3D blob: 0=C, 1=H, 2=W -> TFLite NHWC: 3=C, 1=H, 2=W
                    int tflAxis = ncnnAxis switch
                    {
                        0 or -3 => 3,
                        1 or -2 => 1,
                        2 or -1 => 2,
                        _ => throw new NotSupportedException($"不支持的 Concat 轴: {ncnnAxis} ({layerName})")
                    };
                    int[] ins = bottoms.Select(ResolveId).ToArray();
                    Shape3 first = ResolveShape(bottoms[0]);
                    int totalC = first.C, outH = first.H, outW = first.W;
                    for (int i = 1; i < bottoms.Length; i++)
                    {
                        Shape3 s = ResolveShape(bottoms[i]);
                        if (tflAxis == 3) totalC += s.C;
                        else if (tflAxis == 1) outH += s.H;
                        else if (tflAxis == 2) outW += s.W;
                    }
                    int outId = EmitConcat(ins, new[] { 1, outH, outW, totalC }, tflAxis, layerName);
                    blobToTensor[tops[0]] = outId;
                    blobToShape[tops[0]] = new Shape3(totalC, outH, outW);
                    break;
                }
                case "Eltwise":
                {
                    int opType = GetInt(p, 0, 1);
                    if (opType != 1) throw new NotSupportedException($"不支持的 Eltwise 类型: {opType} ({layerName})");
                    float[]? coeffs = GetFloatArray(p, -23301);
                    Shape3 outS = ResolveShape(bottoms[0]);
                    int[] shape = { 1, outS.H, outS.W, outS.C };
                    int[] scaled = new int[bottoms.Length];
                    for (int i = 0; i < bottoms.Length; i++)
                    {
                        int id = ResolveId(bottoms[i]);
                        float c = (coeffs != null && i < coeffs.Length) ? coeffs[i] : 1f;
                        if (Math.Abs(c - 1f) < 1e-7f)
                        {
                            scaled[i] = id;
                        }
                        else
                        {
                            int cId = AddFloatConst(new[] { c }, new[] { 1 }, layerName + $"_c{i}");
                            scaled[i] = EmitBinaryOp(OpMul, OptMul, id, cId, shape, layerName + $"_m{i}");
                        }
                    }
                    int acc = scaled[0];
                    for (int i = 1; i < scaled.Length; i++)
                    {
                        acc = EmitBinaryOp(OpAdd, OptAdd, acc, scaled[i], shape, i == scaled.Length - 1 ? layerName : layerName + $"_s{i}");
                    }
                    blobToTensor[tops[0]] = acc;
                    blobToShape[tops[0]] = outS;
                    break;
                }
                case "PixelShuffle":
                {
                    int srcId = ResolveId(bottoms[0]);
                    Shape3 inS = ResolveShape(bottoms[0]);
                    int r = GetInt(p, 0, 1);
                    int mode = GetInt(p, 1, 0);
                    if (mode != 0) throw new NotSupportedException($"不支持的 PixelShuffle mode={mode} ({layerName})");
                    int outC = inS.C / (r * r);
                    int outH = inS.H * r;
                    int outW = inS.W * r;
                    int h = inS.H, w = inS.W;

                    // Check if direct predecessor is a single-consumer Conv2D without activation: reorder CRD->DCR offline!
                    string rawSrc = RawResolve(bottoms[0]);
                    int dcrId;
                    if (convByTensor.TryGetValue(srcId, out ConvInfo? conv) &&
                        conv.OutC == inS.C &&
                        refCounts.GetValueOrDefault(rawSrc) == 1 &&
                        conv.ActType == 0)
                    {
                        // Reorder conv output channels from CRD (c*r*r + dy*r + dx) to DCR ((dy*r + dx)*outC + c)
                        int rr = r * r;
                        float[] newW = new float[conv.WeightsOihw.Length];
                        int innerLen = conv.InC * conv.Kh * conv.Kw;
                        for (int c = 0; c < outC; c++)
                        {
                            for (int s = 0; s < rr; s++)
                            {
                                int srcO = c * rr + s;
                                int dstO = s * outC + c;
                                Array.Copy(conv.WeightsOihw, srcO * innerLen, newW, dstO * innerLen, innerLen);
                            }
                        }
                        float[] newOhwi = TransposeOihwToOhwi(newW, conv.OutC, conv.InC, conv.Kh, conv.Kw);
                        byte[] newWBytes = new byte[checked(newOhwi.Length * 4)];
                        Buffer.BlockCopy(newOhwi, 0, newWBytes, 0, newWBytes.Length);
                        buffers[tensors[conv.WeightTensorId].BufferIndex] = newWBytes;
                        if (conv.Bias != null && conv.BiasTensorId >= 0)
                        {
                            float[] newB = new float[conv.Bias.Length];
                            for (int c = 0; c < outC; c++)
                                for (int s = 0; s < rr; s++)
                                    newB[s * outC + c] = conv.Bias[c * rr + s];
                            byte[] newBBytes = new byte[checked(newB.Length * 4)];
                            Buffer.BlockCopy(newB, 0, newBBytes, 0, newBBytes.Length);
                            buffers[tensors[conv.BiasTensorId].BufferIndex] = newBBytes;
                        }
                        dcrId = srcId;
                    }
                    else
                    {
                        // Generic <=4D CRD -> DCR conversion: [H*W, C, r*r] -> transpose([0,2,1]) -> [H*W, r*r, C]
                        int crd = EmitReshape(srcId, new[] { h * w, outC, r * r }, layerName + "_crd");
                        dcrId = EmitTranspose(crd, new[] { h * w, outC, r * r }, new[] { 0, 2, 1 }, layerName + "_dcr");
                    }

                    // DCR unfold using <=4D ops only: [H, W, r, r*C] -> transpose([0,2,1,3]) -> [1, H*r, W*r, C]
                    int r1 = EmitReshape(dcrId, new[] { h, w, r, r * outC }, layerName + "_r1");
                    int tr = EmitTranspose(r1, new[] { h, w, r, r * outC }, new[] { 0, 2, 1, 3 }, layerName + "_tr");
                    int outId = EmitReshape(tr, new[] { 1, outH, outW, outC }, layerName);
                    blobToTensor[tops[0]] = outId;
                    blobToShape[tops[0]] = new Shape3(outC, outH, outW);
                    break;
                }
                case "Interp":
                {
                    int srcId = ResolveId(bottoms[0]);
                    Shape3 inS = ResolveShape(bottoms[0]);
                    int resizeType = GetInt(p, 0, 1);
                    float hScale = GetFloat(p, 1, 1f);
                    float wScale = GetFloat(p, 2, 1f);
                    int fixedH = GetInt(p, 3, 0);
                    int fixedW = GetInt(p, 4, 0);
                    int outH = fixedH > 0 ? fixedH : (int)(inS.H * hScale);
                    int outW = fixedW > 0 ? fixedW : (int)(inS.W * wScale);
                    if (outH <= 0 || outW <= 0)
                        throw new InvalidDataException($"Interp {layerName} 输出尺寸非法: {outH}x{outW}");

                    int outId;
                    if (resizeType == 1)
                    {
                        int sizeId = AddInt32Const(new[] { outH, outW }, new[] { 2 }, layerName + "_sz");
                        outId = AddIntermediate(new[] { 1, outH, outW, inS.C }, layerName);
                        MarkConsumed(srcId);
                        ops.Add(new OpDef(OpResizeNearestNeighbor, new[] { srcId, sizeId }, new[] { outId },
                            OptResizeNearestNeighbor, fb => BuildResizeNearestOptions(fb, alignCorners: false, halfPixelCenters: false)));
                    }
                    else if (resizeType == 2)
                    {
                        int sizeId = AddInt32Const(new[] { outH, outW }, new[] { 2 }, layerName + "_sz");
                        outId = AddIntermediate(new[] { 1, outH, outW, inS.C }, layerName);
                        MarkConsumed(srcId);
                        ops.Add(new OpDef(OpResizeBilinear, new[] { srcId, sizeId }, new[] { outId },
                            OptResizeBilinear, fb => BuildResizeBilinearOptions(fb, alignCorners: false, halfPixelCenters: true)));
                    }
                    else if (resizeType == 3)
                    {
                        outId = EmitBicubicSeparable(srcId, inS.H, inS.W, inS.C, outH, outW, layerName);
                    }
                    else
                    {
                        throw new NotSupportedException($"不支持的 Interp resize_type={resizeType} ({layerName})");
                    }
                    blobToTensor[tops[0]] = outId;
                    blobToShape[tops[0]] = new Shape3(inS.C, outH, outW);
                    break;
                }
                case "Pooling":
                {
                    int srcId = ResolveId(bottoms[0]);
                    Shape3 inS = ResolveShape(bottoms[0]);
                    int poolType = GetInt(p, 0, 0);
                    int globalPool = GetInt(p, 4, 0);
                    if (poolType != 1 || globalPool != 1)
                        throw new NotSupportedException($"仅支持全局平均池化 Pooling(0=1,4=1): {layerName}");
                    int axesId = AddInt32Const(new[] { 1, 2 }, new[] { 2 }, layerName + "_axes");
                    int outId = AddIntermediate(new[] { 1, 1, 1, inS.C }, layerName);
                    MarkConsumed(srcId);
                    ops.Add(new OpDef(OpMean, new[] { srcId, axesId }, new[] { outId },
                        OptReducer, fb => BuildReducerOptions(fb, keepDims: true)));
                    blobToTensor[tops[0]] = outId;
                    blobToShape[tops[0]] = new Shape3(inS.C, 1, 1);
                    break;
                }
                case "InnerProduct":
                {
                    int srcId = ResolveId(bottoms[0]);
                    Shape3 inS = ResolveShape(bottoms[0]);
                    int outC = GetInt(p, 0, 0);
                    int biasTerm = GetInt(p, 1, 0);
                    int weightSize = GetInt(p, 2, 0);
                    int actType = GetInt(p, 9, 0);
                    float[]? actParams = GetFloatArray(p, -23310);

                    if (inS.H != 1 || inS.W != 1)
                        throw new NotSupportedException($"InnerProduct 仅支持 1x1 空间特征: {layerName}");
                    int expectedW = checked(outC * inS.C);
                    if (weightSize > 0 && weightSize != expectedW)
                        throw new InvalidDataException($"InnerProduct {layerName} 权重元素数不匹配");

                    float[] w = ReadTaggedFloats(reader, weightSize > 0 ? weightSize : expectedW);
                    float[]? bias = biasTerm == 1 ? ReadRawFloats(reader, outC) : null;
                    // For 1x1, OIHW == OHWI identically.
                    byte fusedAct = actType == 1 ? ActRelu : ActNone;
                    int outId = EmitConv2D(srcId, new[] { 1, 1, 1, inS.C }, w, outC, 1, 1, inS.C,
                        bias, 1, 1, 1, 1, PadValid, fusedAct, layerName);
                    if (actType != 0 && actType != 1)
                        outId = ApplyActivation(outId, actType, actParams, new[] { 1, 1, 1, outC }, layerName);

                    blobToTensor[tops[0]] = outId;
                    blobToShape[tops[0]] = new Shape3(outC, 1, 1);
                    break;
                }
                case "Crop":
                {
                    int srcId = ResolveId(bottoms[0]);
                    Shape3 inS = ResolveShape(bottoms[0]);
                    long[] startsRaw = GetIntArray(p, -23309) ?? Array.Empty<long>();
                    long[] endsRaw = GetIntArray(p, -23310) ?? Array.Empty<long>();
                    long[] axesRaw = GetIntArray(p, -23311) ?? Array.Empty<long>();
                    if (startsRaw.Length == 0 || startsRaw.Length != endsRaw.Length || startsRaw.Length != axesRaw.Length)
                        throw new NotSupportedException($"Crop {layerName} 仅支持显式 starts/ends/axes 数组");

                    int[] srcShape = { 1, inS.H, inS.W, inS.C };
                    int[] begin = { 0, 0, 0, 0 };
                    int[] end = { 1, inS.H, inS.W, inS.C };
                    for (int i = 0; i < axesRaw.Length; i++)
                    {
                        // ncnn 3D blob axes: -3=C, -2=H, -1=W -> NHWC: 3=C, 1=H, 2=W
                        int nhwcAxis = (int)axesRaw[i] switch
                        {
                            -3 or 0 => 3,
                            -2 or 1 => 1,
                            -1 or 2 => 2,
                            _ => throw new NotSupportedException($"Crop {layerName} 非法轴: {axesRaw[i]}")
                        };
                        int dim = srcShape[nhwcAxis];
                        int s = (int)(startsRaw[i] < 0 ? dim + startsRaw[i] : startsRaw[i]);
                        int e = (int)(endsRaw[i] < 0 ? dim + endsRaw[i] : endsRaw[i]);
                        if (s < 0 || e > dim || e <= s)
                            throw new InvalidDataException($"Crop {layerName} 区间越界: axis={nhwcAxis} [{s},{e}) dim={dim}");
                        begin[nhwcAxis] = s;
                        end[nhwcAxis] = e;
                    }
                    int outId = EmitStridedSlice(srcId, srcShape, begin, end, layerName);
                    blobToTensor[tops[0]] = outId;
                    blobToShape[tops[0]] = new Shape3(end[3] - begin[3], end[1] - begin[1], end[2] - begin[2]);
                    break;
                }
                default:
                    throw new NotSupportedException($"不支持的 ncnn 算子: {op} ({layerName})");
            }
        }

        if (inputTensorId < 0)
            throw new InvalidDataException($"模型缺少 Input 层: {paramPath}");

        int outputTensorId = -1;
        for (int i = producedOrder.Count - 1; i >= 0; i--)
        {
            if (!consumedTensors.Contains(producedOrder[i]))
            {
                outputTensorId = producedOrder[i];
                break;
            }
        }
        if (outputTensorId < 0)
            throw new InvalidDataException($"无法确定模型输出张量: {paramPath}");

        int[] finalShape = tensors[outputTensorId].Shape;
        if (finalShape.Length != 4 || finalShape[0] != 1)
            throw new InvalidDataException("TFLite 输出张量必须是单批次 NHWC");
        outputHeight = finalShape[1];
        outputWidth = finalShape[2];
        outputChannels = finalShape[3];
        if (outputWidth <= 0 || outputHeight <= 0 || outputChannels <= 0 ||
            outputWidth > int.MaxValue / outputHeight / outputChannels)
            throw new InvalidDataException("TFLite 输出张量尺寸无效");

        return SerializeTflite(tensors, ops, buffers, inputTensorId, outputTensorId);
    }

    private static float[] CubicKeysWeights(float x, float a)
    {
        float[] w = new float[4];
        for (int k = -1; k <= 2; k++)
        {
            float d = MathF.Abs(x - k);
            if (d <= 1f)
                w[k + 1] = ((a + 2f) * d - (a + 3f)) * d * d + 1f;
            else if (d < 2f)
                w[k + 1] = ((a * d - 5f * a) * d + 8f * a) * d - 4f * a;
            else
                w[k + 1] = 0f;
        }
        return w;
    }

    private static byte ChoosePadding(int inH, int inW, int effKh, int effKw, int sh, int sw,
        int pt, int pb, int pl, int pr, int outH, int outW)
    {
        if (pt == 0 && pb == 0 && pl == 0 && pr == 0)
            return PadValid;
        int sameOutH = (inH + sh - 1) / sh;
        int sameOutW = (inW + sw - 1) / sw;
        int needH = Math.Max(0, (sameOutH - 1) * sh + effKh - inH);
        int needW = Math.Max(0, (sameOutW - 1) * sw + effKw - inW);
        if (sameOutH == outH && sameOutW == outW &&
            pt == needH / 2 && pb == needH - pt &&
            pl == needW / 2 && pr == needW - pl)
            return PadSame;
        return 255; // explicit PAD + VALID
    }

    private static float[] TransposeOihwToOhwi(float[] src, int outC, int inC, int kh, int kw)
    {
        float[] dst = new float[src.Length];
        int hw = kh * kw;
        for (int o = 0; o < outC; o++)
        {
            int oBase = o * inC * hw;
            for (int y = 0; y < kh; y++)
            {
                for (int x = 0; x < kw; x++)
                {
                    int k = y * kw + x;
                    int dstBase = (o * hw + k) * inC;
                    for (int i = 0; i < inC; i++)
                        dst[dstBase + i] = src[oBase + i * hw + k];
                }
            }
        }
        return dst;
    }

    private static float[] TransposeChwToHwc(float[] src, int c, int h, int w)
    {
        float[] dst = new float[src.Length];
        int hw = h * w;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int idx = y * w + x;
                int dstBase = idx * c;
                for (int ch = 0; ch < c; ch++)
                    dst[dstBase + ch] = src[ch * hw + idx];
            }
        return dst;
    }

    private static float[] ReadTaggedFloats(BinaryReader reader, int count)
    {
        uint tag = reader.ReadUInt32();
        if (tag == 0u) return ReadRawFloats(reader, count);
        if (tag == Fp16Tag)
        {
            if (count < 0 || count * 2L + (count & 1) * 2 > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new EndOfStreamException("ncnn bin FP16 权重或对齐填充不足");
            float[] dst = new float[count];
            byte[] raw = reader.ReadBytes(checked(count * 2));
            if (raw.Length != count * 2)
                throw new EndOfStreamException("ncnn bin FP16 权重数据不足");
            for (int i = 0; i < count; i++)
            {
                ushort bits = (ushort)(raw[i * 2] | (raw[i * 2 + 1] << 8));
                dst[i] = (float)BitConverter.UInt16BitsToHalf(bits);
            }
            if ((count & 1) != 0) _ = reader.ReadUInt16();
            return dst;
        }
        throw new InvalidDataException($"不支持的 ncnn 权重存储标签: 0x{tag:X8}");
    }

    private static float[] ReadRawFloats(BinaryReader reader, int count)
    {
        int bytes = checked(count * 4);
        if (bytes < 0 || bytes > reader.BaseStream.Length - reader.BaseStream.Position)
            throw new EndOfStreamException("ncnn bin FP32 权重数据不足");
        byte[] raw = reader.ReadBytes(bytes);
        if (raw.Length != bytes)
            throw new EndOfStreamException($"ncnn bin FP32 权重数据不足: 需要 {bytes}B，实际 {raw.Length}B");
        float[] dst = new float[count];
        Buffer.BlockCopy(raw, 0, dst, 0, bytes);
        return dst;
    }

    private static int GetInt(Dictionary<int, string> p, int key, int def)
    {
        if (!p.TryGetValue(key, out string? v)) return def;
        if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r)) return r;
        return (int)Math.Round(double.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture));
    }

    private static float GetFloat(Dictionary<int, string> p, int key, float def) =>
        p.TryGetValue(key, out string? v) ? float.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture) : def;

    private static float[]? GetFloatArray(Dictionary<int, string> p, int key)
    {
        if (!p.TryGetValue(key, out string? v)) return null;
        string[] segs = v.Split(',');
        if (segs.Length < 1) return null;
        int n = int.Parse(segs[0], CultureInfo.InvariantCulture);
        if (n <= 0 || segs.Length < n + 1) return null;
        float[] res = new float[n];
        for (int i = 0; i < n; i++)
            res[i] = float.Parse(segs[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture);
        return res;
    }

    private static long[]? GetIntArray(Dictionary<int, string> p, int key)
    {
        if (!p.TryGetValue(key, out string? v)) return null;
        string[] segs = v.Split(',');
        if (segs.Length < 1) return null;
        int n = int.Parse(segs[0], CultureInfo.InvariantCulture);
        if (n <= 0 || segs.Length < n + 1) return null;
        long[] res = new long[n];
        for (int i = 0; i < n; i++)
            res[i] = long.Parse(segs[i + 1], CultureInfo.InvariantCulture);
        return res;
    }

    // --- TFLite FlatBuffer table builders ---
    private static int BuildEmptyTable(FbBuilder fb)
    {
        fb.StartTable(0);
        return fb.EndTable();
    }

    private static int BuildConv2DOptions(FbBuilder fb, byte padding, int sw, int sh, byte act, int dw, int dh)
    {
        fb.StartTable(6);
        fb.AddByte(0, padding, PadSame);
        fb.AddInt(1, sw, 0);
        fb.AddInt(2, sh, 0);
        fb.AddByte(3, act, ActNone);
        fb.AddInt(4, dw, 1);
        fb.AddInt(5, dh, 1);
        return fb.EndTable();
    }

    private static int BuildDepthwiseConv2DOptions(FbBuilder fb, byte padding, int sw, int sh, int mult, byte act, int dw, int dh)
    {
        fb.StartTable(7);
        fb.AddByte(0, padding, PadSame);
        fb.AddInt(1, sw, 0);
        fb.AddInt(2, sh, 0);
        fb.AddInt(3, mult, 0);
        fb.AddByte(4, act, ActNone);
        fb.AddInt(5, dw, 1);
        fb.AddInt(6, dh, 1);
        return fb.EndTable();
    }

    private static int BuildTransposeConvOptions(FbBuilder fb, byte padding, int sw, int sh, byte act)
    {
        fb.StartTable(4);
        fb.AddByte(0, padding, PadSame);
        fb.AddInt(1, sw, 0);
        fb.AddInt(2, sh, 0);
        fb.AddByte(3, act, ActNone);
        return fb.EndTable();
    }

    private static int BuildConcatOptions(FbBuilder fb, int axis)
    {
        fb.StartTable(2);
        fb.AddInt(0, axis, 0);
        fb.AddByte(1, ActNone, ActNone);
        return fb.EndTable();
    }

    private static int BuildAddSubOptions(FbBuilder fb, byte act)
    {
        fb.StartTable(2);
        fb.AddByte(0, act, ActNone);
        fb.AddBool(1, true, true);
        return fb.EndTable();
    }

    private static int BuildMulDivOptions(FbBuilder fb, byte act)
    {
        fb.StartTable(1);
        fb.AddByte(0, act, ActNone);
        return fb.EndTable();
    }

    private static int BuildLeakyReluOptions(FbBuilder fb, float alpha)
    {
        fb.StartTable(1);
        fb.AddFloat(0, alpha, 0f);
        return fb.EndTable();
    }

    private static int BuildReshapeOptions(FbBuilder fb, int[] newShape)
    {
        int shapeVec = fb.CreateIntVector(newShape);
        fb.StartTable(1);
        fb.AddOffset(0, shapeVec);
        return fb.EndTable();
    }

    private static int BuildResizeNearestOptions(FbBuilder fb, bool alignCorners, bool halfPixelCenters)
    {
        fb.StartTable(2);
        fb.AddBool(0, alignCorners, false);
        fb.AddBool(1, halfPixelCenters, false);
        return fb.EndTable();
    }

    private static int BuildResizeBilinearOptions(FbBuilder fb, bool alignCorners, bool halfPixelCenters)
    {
        fb.StartTable(4);
        fb.AddBool(2, alignCorners, false);
        fb.AddBool(3, halfPixelCenters, false);
        return fb.EndTable();
    }

    private static int BuildReducerOptions(FbBuilder fb, bool keepDims)
    {
        fb.StartTable(1);
        fb.AddBool(0, keepDims, false);
        return fb.EndTable();
    }

    private static int BuildStridedSliceOptions(FbBuilder fb, int beginMask, int endMask, int ellipsisMask, int newAxisMask, int shrinkAxisMask)
    {
        fb.StartTable(6);
        fb.AddInt(0, beginMask, 0);
        fb.AddInt(1, endMask, 0);
        fb.AddInt(2, ellipsisMask, 0);
        fb.AddInt(3, newAxisMask, 0);
        fb.AddInt(4, shrinkAxisMask, 0);
        fb.AddBool(5, false, false);
        return fb.EndTable();
    }

    private static byte[] SerializeTflite(
        List<TensorDef> tensors,
        List<OpDef> ops,
        List<byte[]> buffers,
        int inputTensorId,
        int outputTensorId)
    {
        var fb = new FbBuilder(1024 * 1024);

        // Deduplicate OperatorCode entries in order of first use.
        var opcodeMap = new Dictionary<int, int>();
        var opcodes = new List<int>();
        foreach (var op in ops)
        {
            if (!opcodeMap.ContainsKey(op.Opcode))
            {
                opcodeMap[op.Opcode] = opcodes.Count;
                opcodes.Add(op.Opcode);
            }
        }

        // 1. Buffers (with 16-byte aligned data vectors for weight blobs)
        int[] bufOffsets = new int[buffers.Count];
        for (int i = 0; i < buffers.Count; i++)
        {
            byte[] data = buffers[i];
            if (data.Length > 0)
            {
                int dataVec = fb.CreateByteVectorAligned16(data);
                fb.StartTable(3);
                fb.AddOffset(0, dataVec);
                bufOffsets[i] = fb.EndTable();
            }
            else
            {
                fb.StartTable(3);
                bufOffsets[i] = fb.EndTable();
            }
        }
        int buffersVec = fb.CreateOffsetVector(bufOffsets);

        // 2. OperatorCodes
        int[] opCodeOffsets = new int[opcodes.Count];
        for (int i = 0; i < opcodes.Count; i++)
        {
            int code = opcodes[i];
            int ver = code switch
            {
                OpConv2D => 3,
                OpDepthwiseConv2D => 3,
                OpTransposeConv => 3,
                OpAdd or OpSub => 2,
                OpResizeNearestNeighbor => 3,
                OpResizeBilinear => 3,
                _ => 1
            };
            fb.StartTable(4);
            fb.AddByte(0, code < 127 ? (byte)code : (byte)127, 0);
            fb.AddInt(2, ver, 1);
            fb.AddInt(3, code, 0);
            opCodeOffsets[i] = fb.EndTable();
        }
        int opCodesVec = fb.CreateOffsetVector(opCodeOffsets);

        // 3. Tensors
        int[] tensorOffsets = new int[tensors.Count];
        for (int i = 0; i < tensors.Count; i++)
        {
            var t = tensors[i];
            int nameOff = fb.CreateString(t.Name);
            int shapeVec = fb.CreateIntVector(t.Shape);
            fb.StartTable(7);
            fb.AddOffset(0, shapeVec);
            fb.AddByte(1, t.Type, TypeFloat32);
            fb.AddUInt(2, (uint)t.BufferIndex, 0);
            fb.AddOffset(3, nameOff);
            tensorOffsets[i] = fb.EndTable();
        }
        int tensorsVec = fb.CreateOffsetVector(tensorOffsets);

        // 4. Operators
        int[] opOffsets = new int[ops.Count];
        for (int i = 0; i < ops.Count; i++)
        {
            var op = ops[i];
            int optOff = 0;
            if (op.OptionsType == OptResizeBilinear)
                optOff = BuildResizeBilinearOptions(fb, false, true);
            else if (op.BuildOptions != null)
                optOff = op.BuildOptions(fb);
            int outsVec = fb.CreateIntVector(op.Outputs);
            int insVec = fb.CreateIntVector(op.Inputs);
            fb.StartTable(7);
            fb.AddUInt(0, (uint)opcodeMap[op.Opcode], 0);
            fb.AddOffset(1, insVec);
            fb.AddOffset(2, outsVec);
            if (op.OptionsType != OptNone && optOff != 0)
            {
                fb.AddByte(3, op.OptionsType, 0);
                fb.AddOffset(4, optOff);
            }
            opOffsets[i] = fb.EndTable();
        }
        int opsVec = fb.CreateOffsetVector(opOffsets);

        // 5. SubGraph
        int sgName = fb.CreateString("main");
        int sgInputs = fb.CreateIntVector(new[] { inputTensorId });
        int sgOutputs = fb.CreateIntVector(new[] { outputTensorId });
        fb.StartTable(5);
        fb.AddOffset(0, tensorsVec);
        fb.AddOffset(1, sgInputs);
        fb.AddOffset(2, sgOutputs);
        fb.AddOffset(3, opsVec);
        fb.AddOffset(4, sgName);
        int sgOff = fb.EndTable();
        int subgraphsVec = fb.CreateOffsetVector(new[] { sgOff });

        // 6. Model
        int desc = fb.CreateString("ALHProMobile");
        fb.StartTable(5);
        fb.AddUInt(0, 3u, 0); // schema version = 3
        fb.AddOffset(1, opCodesVec);
        fb.AddOffset(2, subgraphsVec);
        fb.AddOffset(3, desc);
        fb.AddOffset(4, buffersVec);
        int modelOff = fb.EndTable();

        return fb.Finish(modelOff, "TFL3");
    }

    // Minimal reverse-growth FlatBuffers builder (little-endian, 16-byte global alignment support).
    private sealed class FbBuilder
    {
        private byte[] _buf;
        private int _space;
        private int _minAlign = 1;
        private int[] _slots = Array.Empty<int>();
        private int _tableStart;
        private readonly Dictionary<int, List<int>> _vtablesByLen = new();

        public FbBuilder(int initialCapacity)
        {
            _buf = new byte[Math.Max(64, initialCapacity)];
            _space = _buf.Length;
        }

        private int Offset => _buf.Length - _space;

        private void Ensure(int bytes)
        {
            if (_space >= bytes) return;
            int oldLen = _buf.Length;
            int newLen = oldLen;
            int used = oldLen - _space;
            while (newLen - used < bytes) newLen = checked(newLen * 2);
            byte[] next = new byte[newLen];
            Buffer.BlockCopy(_buf, _space, next, newLen - used, used);
            _buf = next;
            _space = newLen - used;
        }

        private void Prep(int size, int additionalBytes)
        {
            if (size > _minAlign) _minAlign = size;
            int alignSize = ((~(_buf.Length - _space + additionalBytes)) + 1) & (size - 1);
            Ensure(alignSize + additionalBytes);
            _space -= alignSize;
            Array.Clear(_buf, _space, alignSize);
        }

        private void PutByte(byte v) => _buf[--_space] = v;

        private void PutUShort(ushort v)
        {
            _space -= 2;
            _buf[_space] = (byte)v;
            _buf[_space + 1] = (byte)(v >> 8);
        }

        private void PutInt(int v)
        {
            _space -= 4;
            _buf[_space] = (byte)v;
            _buf[_space + 1] = (byte)(v >> 8);
            _buf[_space + 2] = (byte)(v >> 16);
            _buf[_space + 3] = (byte)(v >> 24);
        }

        private void PutUInt(uint v) => PutInt(unchecked((int)v));

        private void PutFloat(float v) => PutInt(BitConverter.SingleToInt32Bits(v));

        private void PutOffset(int off)
        {
            Prep(4, 0);
            int rel = Offset - off + 4;
            PutInt(rel);
        }

        public void StartTable(int numFields)
        {
            _slots = new int[numFields];
            _tableStart = Offset;
        }

        public void AddBool(int field, bool value, bool defaultValue)
        {
            if (value == defaultValue) return;
            Prep(1, 0);
            PutByte(value ? (byte)1 : (byte)0);
            _slots[field] = Offset;
        }

        public void AddByte(int field, byte value, byte defaultValue)
        {
            if (value == defaultValue) return;
            Prep(1, 0);
            PutByte(value);
            _slots[field] = Offset;
        }

        public void AddInt(int field, int value, int defaultValue)
        {
            if (value == defaultValue) return;
            Prep(4, 0);
            PutInt(value);
            _slots[field] = Offset;
        }

        public void AddUInt(int field, uint value, uint defaultValue)
        {
            if (value == defaultValue) return;
            Prep(4, 0);
            PutUInt(value);
            _slots[field] = Offset;
        }

        public void AddFloat(int field, float value, float defaultValue)
        {
            if (value.Equals(defaultValue)) return;
            Prep(4, 0);
            PutFloat(value);
            _slots[field] = Offset;
        }

        public void AddOffset(int field, int value)
        {
            if (value == 0) return;
            PutOffset(value);
            _slots[field] = Offset;
        }

        public int EndTable()
        {
            Prep(4, 0);
            PutInt(0); // placeholder for vtable soffset
            int objPos = Offset;

            // Build vtable candidate
            int numFields = _slots.Length;
            while (numFields > 0 && _slots[numFields - 1] == 0) numFields--;
            int vtableLen = 4 + numFields * 2;
            ushort objSize = (ushort)(objPos - _tableStart);

            // Check existing vtable deduplication
            int existing = 0;
            if (_vtablesByLen.TryGetValue(vtableLen, out var list))
            {
                foreach (int vtOff in list)
                {
                    int vtStart = _buf.Length - vtOff;
                    ushort exSize = (ushort)(_buf[vtStart + 2] | (_buf[vtStart + 3] << 8));
                    if (exSize != objSize) continue;
                    bool same = true;
                    for (int i = 0; i < numFields; i++)
                    {
                        ushort want = _slots[i] != 0 ? (ushort)(objPos - _slots[i]) : (ushort)0;
                        ushort got = (ushort)(_buf[vtStart + 4 + i * 2] | (_buf[vtStart + 5 + i * 2] << 8));
                        if (want != got) { same = false; break; }
                    }
                    if (same) { existing = vtOff; break; }
                }
            }

            int vtableOff;
            if (existing != 0)
            {
                vtableOff = existing;
            }
            else
            {
                Prep(2, vtableLen);
                for (int i = numFields - 1; i >= 0; i--)
                {
                    ushort rel = _slots[i] != 0 ? (ushort)(objPos - _slots[i]) : (ushort)0;
                    PutUShort(rel);
                }
                PutUShort(objSize);
                PutUShort((ushort)vtableLen);
                vtableOff = Offset;
                if (!_vtablesByLen.TryGetValue(vtableLen, out list))
                {
                    list = new List<int>();
                    _vtablesByLen[vtableLen] = list;
                }
                list.Add(vtableOff);
            }

            // Patch table soffset = vtableOff - objPos (positive means vtable precedes table in buffer)
            int soff = vtableOff - objPos;
            int patchIdx = _buf.Length - objPos;
            _buf[patchIdx] = (byte)soff;
            _buf[patchIdx + 1] = (byte)(soff >> 8);
            _buf[patchIdx + 2] = (byte)(soff >> 16);
            _buf[patchIdx + 3] = (byte)(soff >> 24);
            return objPos;
        }

        public int CreateString(string s)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(s);
            Prep(4, utf8.Length + 1);
            PutByte(0);
            _space -= utf8.Length;
            Buffer.BlockCopy(utf8, 0, _buf, _space, utf8.Length);
            PutInt(utf8.Length);
            return Offset;
        }

        public int CreateByteVectorAligned16(byte[] data)
        {
            Prep(16, data.Length);
            _space -= data.Length;
            Buffer.BlockCopy(data, 0, _buf, _space, data.Length);
            Prep(4, 0);
            PutInt(data.Length);
            return Offset;
        }

        public int CreateIntVector(int[] data)
        {
            Prep(4, data.Length * 4);
            for (int i = data.Length - 1; i >= 0; i--)
                PutInt(data[i]);
            PutInt(data.Length);
            return Offset;
        }

        public int CreateOffsetVector(int[] offsets)
        {
            Prep(4, offsets.Length * 4);
            for (int i = offsets.Length - 1; i >= 0; i--)
                PutOffset(offsets[i]);
            PutInt(offsets.Length);
            return Offset;
        }

        public byte[] Finish(int rootTableOffset, string fileIdentifier)
        {
            if (fileIdentifier.Length != 4) throw new ArgumentException("FlatBuffers 魔数必须为 4 字节");
            int align = Math.Max(16, _minAlign);
            Prep(align, 8);
            for (int i = 3; i >= 0; i--) PutByte((byte)fileIdentifier[i]);
            PutOffset(rootTableOffset);
            int total = _buf.Length - _space;
            byte[] result = new byte[total];
            Buffer.BlockCopy(_buf, _space, result, 0, total);
            return result;
        }
    }
}
