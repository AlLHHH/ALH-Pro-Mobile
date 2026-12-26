#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ALHProMobile.Services;

/// <summary>
/// 纯 C# 端侧 ncnn(.param/.bin) → ONNX(opset 13, ir_version 7) 静态形状转换器。
/// 零外部依赖，覆盖全部 8 款内置超分模型（18 份图），用于在设备上按固定分块尺寸
/// 无损生成 QNN HTP FP16 可编译的静态 ONNX 图（编译缓存落盘后立即删除临时 ONNX）。
/// </summary>
public static class NcnnToOnnxConverter
{
    private const uint Fp16Tag = 0x01306B47u;

    private readonly record struct Shape3(int C, int H, int W);

    private sealed class TensorInit
    {
        public string Name { get; }
        public int DataType { get; } // 1=FLOAT, 7=INT64
        public long[] Dims { get; }
        public byte[] RawBytes { get; }

        public TensorInit(string name, int dataType, long[] dims, byte[] rawBytes)
        {
            Name = name;
            DataType = dataType;
            Dims = dims;
            RawBytes = rawBytes;
        }
    }

    private sealed class Attr
    {
        public string Name { get; }
        public int Type { get; } // 1=FLOAT, 2=INT, 3=STRING, 7=INTS
        public float F { get; }
        public long I { get; }
        public string S { get; } = "";
        public long[]? Is { get; }

        private Attr(string name, int type, float f = 0, long i = 0, string s = "", long[]? isArr = null)
        {
            Name = name;
            Type = type;
            F = f;
            I = i;
            S = s;
            Is = isArr;
        }

        public static Attr Float(string name, float value) => new(name, 1, f: value);
        public static Attr Int(string name, long value) => new(name, 2, i: value);
        public static Attr Str(string name, string value) => new(name, 3, s: value);
        public static Attr Ints(string name, long[] values) => new(name, 7, isArr: values);
    }

    private sealed class OnnxNode
    {
        public string OpType { get; }
        public string Name { get; }
        public string[] Inputs { get; }
        public string[] Outputs { get; }
        public Attr[] Attrs { get; }

        public OnnxNode(string opType, string name, string[] inputs, string[] outputs, params Attr[] attrs)
        {
            OpType = opType;
            Name = name;
            Inputs = inputs;
            Outputs = outputs;
            Attrs = attrs;
        }
    }

    public static void ConvertToFile(
        string paramPath,
        string binPath,
        int inputWidth,
        int inputHeight,
        string outputOnnxPath,
        out int outputWidth,
        out int outputHeight,
        out int outputChannels)
    {
        byte[] bytes = Convert(paramPath, binPath, inputWidth, inputHeight, out outputWidth, out outputHeight, out outputChannels);
        string? dir = Path.GetDirectoryName(outputOnnxPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        string tmp = outputOnnxPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, outputOnnxPath, overwrite: true);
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

        using var binStream = new FileStream(binPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = new BinaryReader(binStream);

        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        var shapes = new Dictionary<string, Shape3>(StringComparer.Ordinal);
        var inits = new List<TensorInit>();
        var nodes = new List<OnnxNode>();
        var producedNames = new HashSet<string>(StringComparer.Ordinal);
        var consumedNames = new HashSet<string>(StringComparer.Ordinal);
        var usedOutputsOrder = new List<string>();
        string inputName = "";
        int uid = 0;

        string NextName(string prefix) => $"{prefix}_{uid++}";
        string Resolve(string blob) => aliases.TryGetValue(blob, out string? mapped) ? mapped : blob;
        Shape3 GetShape(string blob)
        {
            string r = Resolve(blob);
            if (!shapes.TryGetValue(r, out Shape3 s))
                throw new InvalidDataException($"找不到张量形状: {blob} (解析为 {r})");
            return s;
        }
        void RegisterOutput(string name, Shape3 s)
        {
            shapes[name] = s;
            producedNames.Add(name);
            usedOutputsOrder.Add(name);
        }
        void Consume(string name)
        {
            if (name.Length > 0)
                consumedNames.Add(name);
        }

        string AddScalarFloatInit(float value, bool rank0 = false)
        {
            string name = NextName("__const_f");
            byte[] raw = BitConverter.GetBytes(value);
            inits.Add(new TensorInit(name, 1, rank0 ? Array.Empty<long>() : new[] { 1L }, raw));
            return name;
        }

        string AddFloatInit(float[] data, long[] dims)
        {
            string name = NextName("__w");
            byte[] raw = new byte[checked(data.Length * 4)];
            Buffer.BlockCopy(data, 0, raw, 0, raw.Length);
            inits.Add(new TensorInit(name, 1, dims, raw));
            return name;
        }

        string AddInt64Init(long[] data, long[] dims)
        {
            string name = NextName("__i64");
            byte[] raw = new byte[checked(data.Length * 8)];
            Buffer.BlockCopy(data, 0, raw, 0, raw.Length);
            inits.Add(new TensorInit(name, 7, dims, raw));
            return name;
        }

        string ApplyActivation(string src, int actType, float[]? actParams, Shape3 shape, string hint)
        {
            if (actType == 0) return src;
            string dst = NextName(hint + "_act");
            Consume(src);
            switch (actType)
            {
                case 1: // ReLU
                    nodes.Add(new OnnxNode("Relu", dst + "_n", new[] { src }, new[] { dst }));
                    break;
                case 2: // LeakyReLU
                {
                    float slope = (actParams != null && actParams.Length > 0) ? actParams[0] : 0f;
                    nodes.Add(new OnnxNode("LeakyRelu", dst + "_n", new[] { src }, new[] { dst }, Attr.Float("alpha", slope)));
                    break;
                }
                case 4: // Sigmoid
                    nodes.Add(new OnnxNode("Sigmoid", dst + "_n", new[] { src }, new[] { dst }));
                    break;
                default:
                    throw new NotSupportedException($"不支持的 ncnn 激活类型: {actType} ({hint})");
            }
            RegisterOutput(dst, shape);
            return dst;
        }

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
                {
                    p[key] = parts[i][(eq + 1)..];
                }
            }

            switch (op)
            {
                case "Input":
                {
                    if (topCount != 1) throw new NotSupportedException("仅支持单输出 Input 层");
                    inputName = tops[0];
                    shapes[inputName] = new Shape3(3, inputHeight, inputWidth);
                    break;
                }
                case "Split":
                {
                    string src = Resolve(bottoms[0]);
                    Shape3 s = GetShape(src);
                    foreach (string t in tops)
                    {
                        aliases[t] = src;
                        shapes[t] = s;
                    }
                    break;
                }
                case "MemoryData":
                {
                    int w = GetInt(p, 0, 1);
                    int h = GetInt(p, 1, 1);
                    int c = GetInt(p, 2, 1);
                    float[] vals = ReadRawFloats(reader, checked(w * h * c));
                    // Register as a direct initializer under its exact blob name so BinaryOp can consume it.
                    string initName = tops[0];
                    byte[] raw = new byte[checked(vals.Length * 4)];
                    Buffer.BlockCopy(vals, 0, raw, 0, raw.Length);
                    inits.Add(new TensorInit(initName, 1, new long[] { 1, c, h, w }, raw));
                    shapes[initName] = new Shape3(c, h, w);
                    break;
                }
                case "Convolution":
                {
                    string src = Resolve(bottoms[0]);
                    Shape3 inS = GetShape(src);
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

                    float[] w = ReadTaggedFloats(reader, weightSize > 0 ? weightSize : expectedW);
                    float[]? b = biasTerm == 1 ? ReadRawFloats(reader, outC) : null;

                    string wInit = AddFloatInit(w, new long[] { outC, inC / group, kh, kw });
                    string[] nodeInputs = b != null
                        ? new[] { src, wInit, AddFloatInit(b, new long[] { outC }) }
                        : new[] { src, wInit };

                    int effKh = (kh - 1) * dh + 1;
                    int effKw = (kw - 1) * dw + 1;
                    int outH = (inS.H + pt + pb - effKh) / sh + 1;
                    int outW = (inS.W + pl + pr - effKw) / sw + 1;
                    Shape3 outS = new(outC, outH, outW);

                    Consume(src);
                    string convOut = actType == 0 ? tops[0] : NextName(layerName + "_conv");
                    nodes.Add(new OnnxNode("Conv", layerName, nodeInputs, new[] { convOut },
                        Attr.Ints("kernel_shape", new long[] { kh, kw }),
                        Attr.Ints("strides", new long[] { sh, sw }),
                        Attr.Ints("dilations", new long[] { dh, dw }),
                        Attr.Ints("pads", new long[] { pt, pl, pb, pr }),
                        Attr.Int("group", group)));
                    RegisterOutput(convOut, outS);

                    if (actType != 0)
                    {
                        string actOut = ApplyActivation(convOut, actType, actParams, outS, layerName);
                        aliases[tops[0]] = actOut;
                        shapes[tops[0]] = outS;
                    }
                    break;
                }
                case "Deconvolution":
                {
                    string src = Resolve(bottoms[0]);
                    Shape3 inS = GetShape(src);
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

                    int inC = inS.C;
                    int expectedW = checked(outC * inC * kh * kw);
                    if (weightSize > 0 && weightSize != expectedW)
                        throw new InvalidDataException($"Deconvolution {layerName} 权重元素数不匹配: param={weightSize}, shape={expectedW}");

                    // ncnn stores Deconvolution weights as [outC, inC, kH, kW]; ONNX ConvTranspose requires [inC, outC, kH, kW].
                    float[] wOihw = ReadTaggedFloats(reader, weightSize > 0 ? weightSize : expectedW);
                    float[] wIohw = TransposeOihwToIohw(wOihw, outC, inC, kh, kw);
                    float[]? b = biasTerm == 1 ? ReadRawFloats(reader, outC) : null;

                    string wInit = AddFloatInit(wIohw, new long[] { inC, outC, kh, kw });
                    string[] nodeInputs = b != null
                        ? new[] { src, wInit, AddFloatInit(b, new long[] { outC }) }
                        : new[] { src, wInit };

                    int effKh = (kh - 1) * dh + 1;
                    int effKw = (kw - 1) * dw + 1;
                    int outH = (inS.H - 1) * sh - pt - pb + effKh;
                    int outW = (inS.W - 1) * sw - pl - pr + effKw;
                    Shape3 outS = new(outC, outH, outW);

                    Consume(src);
                    string deconvOut = actType == 0 ? tops[0] : NextName(layerName + "_deconv");
                    nodes.Add(new OnnxNode("ConvTranspose", layerName, nodeInputs, new[] { deconvOut },
                        Attr.Ints("kernel_shape", new long[] { kh, kw }),
                        Attr.Ints("strides", new long[] { sh, sw }),
                        Attr.Ints("dilations", new long[] { dh, dw }),
                        Attr.Ints("pads", new long[] { pt, pl, pb, pr })));
                    RegisterOutput(deconvOut, outS);

                    if (actType != 0)
                    {
                        string actOut = ApplyActivation(deconvOut, actType, actParams, outS, layerName);
                        aliases[tops[0]] = actOut;
                        shapes[tops[0]] = outS;
                    }
                    break;
                }
                case "PReLU":
                {
                    string src = Resolve(bottoms[0]);
                    Shape3 inS = GetShape(src);
                    int numSlope = GetInt(p, 0, inS.C);
                    float[] slopes = ReadRawFloats(reader, numSlope);
                    string slopeInit = AddFloatInit(slopes, numSlope == 1 ? new long[] { 1 } : new long[] { numSlope, 1, 1 });
                    Consume(src);
                    nodes.Add(new OnnxNode("PRelu", layerName, new[] { src, slopeInit }, new[] { tops[0] }));
                    RegisterOutput(tops[0], inS);
                    break;
                }
                case "BinaryOp":
                {
                    int opType = GetInt(p, 0, 0);
                    int withScalar = GetInt(p, 1, 0);
                    string onnxOp = opType switch
                    {
                        0 => "Add",
                        1 => "Sub",
                        2 => "Mul",
                        _ => throw new NotSupportedException($"不支持的 BinaryOp 类型: {opType} ({layerName})")
                    };
                    string a = Resolve(bottoms[0]);
                    Shape3 sA = GetShape(a);
                    string b;
                    Shape3 sB;
                    if (withScalar == 1)
                    {
                        float scalar = GetFloat(p, 2, 0f);
                        b = AddScalarFloatInit(scalar, rank0: false);
                        sB = new Shape3(1, 1, 1);
                    }
                    else
                    {
                        b = Resolve(bottoms[1]);
                        sB = GetShape(b);
                    }
                    Shape3 outS = new(Math.Max(sA.C, sB.C), Math.Max(sA.H, sB.H), Math.Max(sA.W, sB.W));
                    Consume(a);
                    if (withScalar == 0) Consume(b);
                    nodes.Add(new OnnxNode(onnxOp, layerName, new[] { a, b }, new[] { tops[0] }));
                    RegisterOutput(tops[0], outS);
                    break;
                }
                case "Clip":
                {
                    string src = Resolve(bottoms[0]);
                    Shape3 inS = GetShape(src);
                    float minV = GetFloat(p, 0, float.MinValue);
                    float maxV = GetFloat(p, 1, float.MaxValue);
                    string minInit = AddScalarFloatInit(minV, rank0: true);
                    string maxInit = AddScalarFloatInit(maxV, rank0: true);
                    Consume(src);
                    nodes.Add(new OnnxNode("Clip", layerName, new[] { src, minInit, maxInit }, new[] { tops[0] }));
                    RegisterOutput(tops[0], inS);
                    break;
                }
                case "Sigmoid":
                {
                    string src = Resolve(bottoms[0]);
                    Shape3 inS = GetShape(src);
                    Consume(src);
                    nodes.Add(new OnnxNode("Sigmoid", layerName, new[] { src }, new[] { tops[0] }));
                    RegisterOutput(tops[0], inS);
                    break;
                }
                case "Swish":
                {
                    string src = Resolve(bottoms[0]);
                    Shape3 inS = GetShape(src);
                    string sig = NextName(layerName + "_sig");
                    Consume(src);
                    nodes.Add(new OnnxNode("Sigmoid", layerName + "_sig_n", new[] { src }, new[] { sig }));
                    RegisterOutput(sig, inS);
                    Consume(sig);
                    nodes.Add(new OnnxNode("Mul", layerName, new[] { src, sig }, new[] { tops[0] }));
                    RegisterOutput(tops[0], inS);
                    break;
                }
                case "Concat":
                {
                    int ncnnAxis = GetInt(p, 0, 0);
                    int onnxAxis = ncnnAxis >= 0 ? ncnnAxis + 1 : ncnnAxis;
                    string[] ins = bottoms.Select(Resolve).ToArray();
                    Shape3 first = GetShape(ins[0]);
                    int totalC = first.C;
                    int outH = first.H;
                    int outW = first.W;
                    Consume(ins[0]);
                    for (int i = 1; i < ins.Length; i++)
                    {
                        Shape3 s = GetShape(ins[i]);
                        Consume(ins[i]);
                        if (onnxAxis == 1) totalC += s.C;
                        else if (onnxAxis == 2) outH += s.H;
                        else if (onnxAxis == 3) outW += s.W;
                    }
                    nodes.Add(new OnnxNode("Concat", layerName, ins, new[] { tops[0] }, Attr.Int("axis", onnxAxis)));
                    RegisterOutput(tops[0], new Shape3(totalC, outH, outW));
                    break;
                }
                case "Eltwise":
                {
                    int opType = GetInt(p, 0, 1); // 1 = SUM
                    if (opType != 1)
                        throw new NotSupportedException($"不支持的 Eltwise 类型: {opType} ({layerName})");
                    float[]? coeffs = GetFloatArray(p, -23301);
                    string[] ins = bottoms.Select(Resolve).ToArray();
                    Shape3 outS = GetShape(ins[0]);
                    string[] scaled = new string[ins.Length];
                    for (int i = 0; i < ins.Length; i++)
                    {
                        Consume(ins[i]);
                        float c = (coeffs != null && i < coeffs.Length) ? coeffs[i] : 1f;
                        if (Math.Abs(c - 1f) < 1e-7f)
                        {
                            scaled[i] = ins[i];
                        }
                        else
                        {
                            string cInit = AddScalarFloatInit(c, rank0: false);
                            string mulOut = NextName(layerName + $"_c{i}");
                            nodes.Add(new OnnxNode("Mul", mulOut + "_n", new[] { ins[i], cInit }, new[] { mulOut }));
                            RegisterOutput(mulOut, GetShape(ins[i]));
                            Consume(mulOut);
                            scaled[i] = mulOut;
                        }
                    }
                    string acc = scaled[0];
                    for (int i = 1; i < scaled.Length; i++)
                    {
                        string dst = (i == scaled.Length - 1) ? tops[0] : NextName(layerName + $"_s{i}");
                        nodes.Add(new OnnxNode("Add", dst + "_n", new[] { acc, scaled[i] }, new[] { dst }));
                        RegisterOutput(dst, outS);
                        if (i < scaled.Length - 1) Consume(dst);
                        acc = dst;
                    }
                    break;
                }
                case "PixelShuffle":
                {
                    string src = Resolve(bottoms[0]);
                    Shape3 inS = GetShape(src);
                    int r = GetInt(p, 0, 1);
                    int mode = GetInt(p, 1, 0);
                    if (mode != 0)
                        throw new NotSupportedException($"不支持的 PixelShuffle mode={mode} ({layerName})");
                    int outC = inS.C / (r * r);
                    Shape3 outS = new(outC, inS.H * r, inS.W * r);
                    Consume(src);
                    nodes.Add(new OnnxNode("DepthToSpace", layerName, new[] { src }, new[] { tops[0] },
                        Attr.Int("blocksize", r),
                        Attr.Str("mode", "CRD")));
                    RegisterOutput(tops[0], outS);
                    break;
                }
                case "Interp":
                {
                    string src = Resolve(bottoms[0]);
                    Shape3 inS = GetShape(src);
                    int resizeType = GetInt(p, 0, 1);
                    float hScale = GetFloat(p, 1, 1f);
                    float wScale = GetFloat(p, 2, 1f);
                    int fixedH = GetInt(p, 3, 0);
                    int fixedW = GetInt(p, 4, 0);
                    int outH = fixedH > 0 ? fixedH : (int)(inS.H * hScale);
                    int outW = fixedW > 0 ? fixedW : (int)(inS.W * wScale);
                    if (outH <= 0 || outW <= 0)
                        throw new InvalidDataException($"Interp {layerName} 输出尺寸非法: {outH}x{outW}");
                    string sizesInit = AddInt64Init(new long[] { 1, inS.C, outH, outW }, new long[] { 4 });
                    Consume(src);
                    var attrs = new List<Attr>();
                    switch (resizeType)
                    {
                        case 1:
                            attrs.Add(Attr.Str("mode", "nearest"));
                            attrs.Add(Attr.Str("coordinate_transformation_mode", "asymmetric"));
                            attrs.Add(Attr.Str("nearest_mode", "floor"));
                            break;
                        case 2:
                            attrs.Add(Attr.Str("mode", "linear"));
                            attrs.Add(Attr.Str("coordinate_transformation_mode", "half_pixel"));
                            break;
                        case 3:
                            attrs.Add(Attr.Str("mode", "cubic"));
                            attrs.Add(Attr.Str("coordinate_transformation_mode", "half_pixel"));
                            attrs.Add(Attr.Float("cubic_coeff_a", -0.75f));
                            break;
                        default:
                            throw new NotSupportedException($"不支持的 Interp resize_type={resizeType} ({layerName})");
                    }
                    nodes.Add(new OnnxNode("Resize", layerName, new[] { src, "", "", sizesInit }, new[] { tops[0] }, attrs.ToArray()));
                    RegisterOutput(tops[0], new Shape3(inS.C, outH, outW));
                    break;
                }
                case "Pooling":
                {
                    string src = Resolve(bottoms[0]);
                    Shape3 inS = GetShape(src);
                    int poolType = GetInt(p, 0, 0);
                    int globalPool = GetInt(p, 4, 0);
                    if (poolType != 1 || globalPool != 1)
                        throw new NotSupportedException($"仅支持全局平均池化 Pooling(0=1,4=1): {layerName}");
                    Consume(src);
                    nodes.Add(new OnnxNode("GlobalAveragePool", layerName, new[] { src }, new[] { tops[0] }));
                    RegisterOutput(tops[0], new Shape3(inS.C, 1, 1));
                    break;
                }
                case "InnerProduct":
                {
                    string src = Resolve(bottoms[0]);
                    Shape3 inS = GetShape(src);
                    int outC = GetInt(p, 0, 0);
                    int biasTerm = GetInt(p, 1, 0);
                    int weightSize = GetInt(p, 2, 0);
                    int actType = GetInt(p, 9, 0);
                    float[]? actParams = GetFloatArray(p, -23310);

                    if (inS.H != 1 || inS.W != 1)
                        throw new NotSupportedException($"InnerProduct 仅支持 1x1 空间特征（当前 {inS.C}x{inS.H}x{inS.W}）: {layerName}");
                    int expectedW = checked(outC * inS.C);
                    if (weightSize > 0 && weightSize != expectedW)
                        throw new InvalidDataException($"InnerProduct {layerName} 权重元素数不匹配: param={weightSize}, shape={expectedW}");

                    float[] w = ReadTaggedFloats(reader, weightSize > 0 ? weightSize : expectedW);
                    float[]? b = biasTerm == 1 ? ReadRawFloats(reader, outC) : null;
                    string wInit = AddFloatInit(w, new long[] { outC, inS.C, 1, 1 });
                    string[] nodeInputs = b != null
                        ? new[] { src, wInit, AddFloatInit(b, new long[] { outC }) }
                        : new[] { src, wInit };

                    Shape3 outS = new(outC, 1, 1);
                    Consume(src);
                    string convOut = actType == 0 ? tops[0] : NextName(layerName + "_fc");
                    nodes.Add(new OnnxNode("Conv", layerName, nodeInputs, new[] { convOut },
                        Attr.Ints("kernel_shape", new long[] { 1, 1 }),
                        Attr.Ints("strides", new long[] { 1, 1 }),
                        Attr.Ints("pads", new long[] { 0, 0, 0, 0 })));
                    RegisterOutput(convOut, outS);
                    if (actType != 0)
                    {
                        string actOut = ApplyActivation(convOut, actType, actParams, outS, layerName);
                        aliases[tops[0]] = actOut;
                        shapes[tops[0]] = outS;
                    }
                    break;
                }
                case "Crop":
                {
                    string src = Resolve(bottoms[0]);
                    Shape3 inS = GetShape(src);
                    long[] startsRaw = GetIntArray(p, -23309) ?? Array.Empty<long>();
                    long[] endsRaw = GetIntArray(p, -23310) ?? Array.Empty<long>();
                    long[] axesRaw = GetIntArray(p, -23311) ?? Array.Empty<long>();
                    if (startsRaw.Length == 0 || startsRaw.Length != endsRaw.Length || startsRaw.Length != axesRaw.Length)
                        throw new NotSupportedException($"Crop {layerName} 仅支持显式 starts/ends/axes 数组");

                    int[] dims = { 1, inS.C, inS.H, inS.W };
                    long[] axes = new long[axesRaw.Length];
                    long[] starts = new long[startsRaw.Length];
                    long[] ends = new long[endsRaw.Length];
                    for (int i = 0; i < axesRaw.Length; i++)
                    {
                        // ncnn 3D blob axes (-3=C, -2=H, -1=W) map to ONNX 4D NCHW axes (1=C, 2=H, 3=W).
                        int onnxAxis = (int)(axesRaw[i] < 0 ? 4 + axesRaw[i] : axesRaw[i] + 1);
                        if (onnxAxis is < 1 or > 3)
                            throw new NotSupportedException($"Crop {layerName} 非法轴: {axesRaw[i]}");
                        int dim = dims[onnxAxis];
                        long s = startsRaw[i] < 0 ? dim + startsRaw[i] : startsRaw[i];
                        long e = endsRaw[i] < 0 ? dim + endsRaw[i] : endsRaw[i];
                        if (s < 0 || e > dim || e <= s)
                            throw new InvalidDataException($"Crop {layerName} 区间越界: axis={onnxAxis} [{s},{e}) dim={dim}");
                        axes[i] = onnxAxis;
                        starts[i] = s;
                        ends[i] = e;
                        dims[onnxAxis] = (int)(e - s);
                    }
                    string sInit = AddInt64Init(starts, new long[] { starts.Length });
                    string eInit = AddInt64Init(ends, new long[] { ends.Length });
                    string aInit = AddInt64Init(axes, new long[] { axes.Length });
                    Consume(src);
                    nodes.Add(new OnnxNode("Slice", layerName, new[] { src, sInit, eInit, aInit }, new[] { tops[0] }));
                    RegisterOutput(tops[0], new Shape3(dims[1], dims[2], dims[3]));
                    break;
                }
                default:
                    throw new NotSupportedException($"不支持的 ncnn 算子: {op} ({layerName})");
            }
        }

        if (inputName.Length == 0)
            throw new InvalidDataException($"模型缺少 Input 层: {paramPath}");

        string? outputName = null;
        for (int i = usedOutputsOrder.Count - 1; i >= 0; i--)
        {
            string candidate = usedOutputsOrder[i];
            if (!consumedNames.Contains(candidate))
            {
                outputName = candidate;
                break;
            }
        }
        if (outputName == null)
            throw new InvalidDataException($"无法确定模型输出张量: {paramPath}");

        Shape3 finalShape = shapes[outputName];
        outputChannels = finalShape.C;
        outputHeight = finalShape.H;
        outputWidth = finalShape.W;
        if (outputWidth <= 0 || outputHeight <= 0 || outputChannels <= 0 ||
            outputWidth > int.MaxValue / outputHeight / outputChannels)
            throw new InvalidDataException("ONNX 输出张量尺寸无效");

        return SerializeModel(inputName, new[] { 1L, 3L, inputHeight, inputWidth },
            outputName, new[] { 1L, finalShape.C, finalShape.H, finalShape.W },
            nodes, inits);
    }

    private static float[] TransposeOihwToIohw(float[] src, int outC, int inC, int kh, int kw)
    {
        float[] dst = new float[src.Length];
        int k = kh * kw;
        for (int o = 0; o < outC; o++)
        {
            for (int i = 0; i < inC; i++)
            {
                int srcOff = (o * inC + i) * k;
                int dstOff = (i * outC + o) * k;
                Array.Copy(src, srcOff, dst, dstOff, k);
            }
        }
        return dst;
    }

    private static float[] ReadTaggedFloats(BinaryReader reader, int count)
    {
        uint tag = reader.ReadUInt32();
        if (tag == 0u)
        {
            return ReadRawFloats(reader, count);
        }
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
            if ((count & 1) != 0)
            {
                // ncnn aligns FP16 weight blocks to 4 bytes.
                _ = reader.ReadUInt16();
            }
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

    private static float GetFloat(Dictionary<int, string> p, int key, float def)
    {
        if (!p.TryGetValue(key, out string? v)) return def;
        return float.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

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

    // --- Minimal Protobuf wire encoder for ONNX ModelProto (IR v7, opset 13) ---
    private static byte[] SerializeModel(
        string inName, long[] inDims,
        string outName, long[] outDims,
        List<OnnxNode> nodes, List<TensorInit> inits)
    {
        using var graphMs = new MemoryStream();
        foreach (var node in nodes) WriteMessageField(graphMs, 1, SerializeNode(node)); // GraphProto.node
        WriteStringField(graphMs, 2, "alh_upx_static");                                 // GraphProto.name
        foreach (var init in inits) WriteMessageField(graphMs, 5, SerializeTensor(init)); // GraphProto.initializer
        WriteMessageField(graphMs, 11, SerializeValueInfo(inName, 1, inDims));          // GraphProto.input
        WriteMessageField(graphMs, 12, SerializeValueInfo(outName, 1, outDims));        // GraphProto.output

        using var opsetMs = new MemoryStream();
        WriteStringField(opsetMs, 1, "");                                               // domain = ai.onnx
        WriteVarintField(opsetMs, 2, 13);                                               // version = 13

        using var modelMs = new MemoryStream();
        WriteVarintField(modelMs, 1, 7);                                                // ModelProto.ir_version = 7
        WriteStringField(modelMs, 2, "ALHProMobile");                                   // producer_name
        WriteMessageField(modelMs, 7, graphMs.ToArray());                               // graph
        WriteMessageField(modelMs, 8, opsetMs.ToArray());                               // opset_import
        return modelMs.ToArray();
    }

    private static byte[] SerializeNode(OnnxNode node)
    {
        using var ms = new MemoryStream();
        foreach (string inp in node.Inputs) WriteStringField(ms, 1, inp);
        foreach (string outp in node.Outputs) WriteStringField(ms, 2, outp);
        WriteStringField(ms, 3, node.Name);
        WriteStringField(ms, 4, node.OpType);
        foreach (Attr attr in node.Attrs) WriteMessageField(ms, 5, SerializeAttr(attr));
        return ms.ToArray();
    }

    private static byte[] SerializeAttr(Attr a)
    {
        using var ms = new MemoryStream();
        WriteStringField(ms, 1, a.Name);
        switch (a.Type)
        {
            case 1:
                WriteTag(ms, 2, 5); // float f (fixed32)
                ms.Write(BitConverter.GetBytes(a.F));
                break;
            case 2:
                WriteVarintField(ms, 3, (ulong)a.I); // int64 i
                break;
            case 3:
                WriteStringField(ms, 4, a.S); // bytes s
                break;
            case 7:
                if (a.Is != null)
                {
                    foreach (long v in a.Is) WriteVarintField(ms, 8, (ulong)v); // repeated int64 ints
                }
                break;
        }
        WriteVarintField(ms, 20, (ulong)a.Type); // AttributeType type
        return ms.ToArray();
    }

    private static byte[] SerializeTensor(TensorInit t)
    {
        using var ms = new MemoryStream();
        foreach (long d in t.Dims) WriteVarintField(ms, 1, (ulong)d); // repeated int64 dims
        WriteVarintField(ms, 2, (ulong)t.DataType);                   // int32 data_type
        WriteStringField(ms, 8, t.Name);                              // string name
        WriteBytesField(ms, 9, t.RawBytes);                           // bytes raw_data
        return ms.ToArray();
    }

    private static byte[] SerializeValueInfo(string name, int elemType, long[] dims)
    {
        using var shapeMs = new MemoryStream();
        foreach (long d in dims)
        {
            using var dimMs = new MemoryStream();
            WriteVarintField(dimMs, 1, (ulong)d);                     // Dimension.dim_value
            WriteMessageField(shapeMs, 1, dimMs.ToArray());           // TensorShapeProto.dim
        }
        using var tensorTypeMs = new MemoryStream();
        WriteVarintField(tensorTypeMs, 1, (ulong)elemType);           // TypeProto.Tensor.elem_type
        WriteMessageField(tensorTypeMs, 2, shapeMs.ToArray());        // TypeProto.Tensor.shape
        using var typeMs = new MemoryStream();
        WriteMessageField(typeMs, 1, tensorTypeMs.ToArray());         // TypeProto.tensor_type
        using var viMs = new MemoryStream();
        WriteStringField(viMs, 1, name);                              // ValueInfoProto.name
        WriteMessageField(viMs, 2, typeMs.ToArray());                 // ValueInfoProto.type
        return viMs.ToArray();
    }

    private static void WriteTag(Stream s, int fieldNumber, int wireType)
        => WriteVarint(s, (ulong)((fieldNumber << 3) | wireType));

    private static void WriteVarintField(Stream s, int fieldNumber, ulong value)
    {
        WriteTag(s, fieldNumber, 0);
        WriteVarint(s, value);
    }

    private static void WriteStringField(Stream s, int fieldNumber, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        WriteBytesField(s, fieldNumber, bytes);
    }

    private static void WriteBytesField(Stream s, int fieldNumber, byte[] bytes)
    {
        WriteTag(s, fieldNumber, 2);
        WriteVarint(s, (ulong)bytes.Length);
        s.Write(bytes, 0, bytes.Length);
    }

    private static void WriteMessageField(Stream s, int fieldNumber, byte[] bytes)
        => WriteBytesField(s, fieldNumber, bytes);

    private static void WriteVarint(Stream s, ulong value)
    {
        while (value >= 0x80)
        {
            s.WriteByte((byte)((value & 0x7F) | 0x80));
            value >>= 7;
        }
        s.WriteByte((byte)value);
    }
}
