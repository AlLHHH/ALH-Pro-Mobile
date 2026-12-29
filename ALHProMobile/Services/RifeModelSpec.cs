using System;
using System.IO;
using System.Text;

namespace ALHProMobile.Services;

/// <summary>
/// RIFE 模型规格表（取代散落的 Use46 布尔判断）。每个规格明确 param/bin、in2 形态与是否支持半分辨率光流。
/// </summary>
internal sealed class RifeModelSpec
{
	public string Key { get; init; } = "";

	public string Label { get; init; } = "";

	public string ParamAsset { get; init; } = "";

	public string BinAsset { get; init; } = "";

	/// <summary>两组模型都在光流网入口接收显式时间步平面，避免设备端标量广播。</summary>
	public bool TimestepPlane { get; init; }

	/// <summary>是否支持「半分辨率算光流 + 全分辨率原图 Warp」开关（仅均衡档 4.13-lite）。</summary>
	public bool SupportsHalfResFlow { get; init; }

	public string HalfResFlowParamAsset { get; init; } = "";

	/// <summary>本次推理实际使用的图。标准档大图也可自动启用，高质量模型不开放手动开关。</summary>
	public bool HalfResFlow { get; init; }

	public RifeModelSpec WithHalfResFlow(bool enabled)
	{
		if (!enabled || HalfResFlowParamAsset.Length == 0)
		{
			return this;
		}
		return new RifeModelSpec
		{
			Key = Key,
			Label = Label,
			ParamAsset = HalfResFlowParamAsset,
			BinAsset = BinAsset,
			TimestepPlane = TimestepPlane,
			SupportsHalfResFlow = SupportsHalfResFlow,
			HalfResFlowParamAsset = HalfResFlowParamAsset,
			HalfResFlow = true
		};
	}
}

internal static class RifeModels
{
	public const int BalancedIndex = 0;

	public const int QualityIndex = 1;

	/// <summary>不走 ncnn，由 RifeCppEngine 处理。</summary>
	public const int RifeCppIndex = 2;

	public static readonly RifeModelSpec Balanced = new RifeModelSpec
	{
		Key = "rife413_lite",
		Label = "RIFE 4.13-lite 均衡",
		ParamAsset = "models/video/rife413_flownet.param",
		BinAsset = "models/video/rife413_flownet.bin",
		TimestepPlane = true,
		SupportsHalfResFlow = true,
		HalfResFlowParamAsset = "models/video/rife413_halfresflow.param"
	};

	public static readonly RifeModelSpec Quality = new RifeModelSpec
	{
		Key = "rife46",
		Label = "RIFE 4.6 高质量",
		ParamAsset = "models/video/rife46.param",
		BinAsset = "models/video/rife46.bin",
		TimestepPlane = true,
		SupportsHalfResFlow = false,
		HalfResFlowParamAsset = "models/video/rife46_halfresflow.param"
	};

	public static RifeModelSpec ByIndex(int index)
	{
		return (index == QualityIndex) ? Quality : Balanced;
	}

	public static RifeModelSpec Resolve(int modelIndex, bool halfResFlowRequested)
	{
		RifeModelSpec spec = ByIndex(modelIndex);
		if (!spec.SupportsHalfResFlow || !halfResFlowRequested)
		{
			return spec;
		}
		return spec.WithHalfResFlow(enabled: true);
	}

	public static bool SupportsHalfResFlow(int modelIndex)
	{
		return modelIndex == BalancedIndex;
	}
}
