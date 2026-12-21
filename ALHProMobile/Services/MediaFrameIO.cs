using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Android.Graphics;
using Android.Media;
using Java.Nio;
using SkiaSharp;

namespace ALHProMobile.Services;

public static class MediaFrameIO
{
	public readonly record struct BatchFrame(int Index, long PtsUs, string Path, SKBitmap? Bmp = null);

	public sealed class FrameExtractor : IDisposable
	{
		private readonly string _videoPath;

		private readonly double _fpsHint;

		private MediaExtractor? _ex;

		private MediaCodec? _codec;

		private readonly MediaCodec.BufferInfo _info = new MediaCodec.BufferInfo();

		private bool _inputDone;

		private bool _outputDone;

		private bool _statsLogged;

		private int _width;

		private int _height;

		private int _colorFormat;

		private int _noImage;

		private ColorMat _mat;

		private bool _decColorProbed;

		private long _durUs;

		private long _ticksDecode;

		private long _ticksConv;

		private long _ticksEncode;

		private long _ticksOther;

		private MediaMetadataRetriever? _retriever;

		private List<long>? _pts;

		private int _retrieverTotal;

		private int _srcIndex;

		private bool _byIndex;

		private int _produced;

		private const int ProgressEveryFrames = 20;

		private const double ProgressEveryMs = 300.0;

		private int _lastReportFrames;

		private long _lastReportTick;

		public (int Std, int Trc, int Rng) DecodedTags { get; private set; }

		public bool IsEof { get; private set; }

		public bool SequentialMode { get; private set; }

		public bool MemoryMode { get; set; }

		public int ProducedFrames => _produced;

		public int TotalFrames { get; private set; }

		private void ProbeDecoderColor()
		{
			if (_decColorProbed)
			{
				return;
			}
			_decColorProbed = true;
			MediaFormat mediaFormat = _codec?.OutputFormat;
			if (mediaFormat == null)
			{
				return;
			}
			int num = SafeTag(mediaFormat, "color-standard");
			int num2 = SafeTag(mediaFormat, "color-transfer");
			int num3 = SafeTag(mediaFormat, "color-range");
			if (num != 0 || num2 != 0 || num3 != 0)
			{
				DecodedTags = (Std: num, Trc: num2, Rng: num3);
				var (mat, value) = ProbeColor(_videoPath, announce: false, DecodedTags);
				if (mat.Name != _mat.Name)
				{
					AppDebug.LogD("源片容器没写色彩标签:按码流里的声明换算为 " + mat.Name);
				}
				_mat = mat;
				AppDebug.LogD($"拆帧色彩:{mat.Name} · {value} · 解码器报 std={num}/trc={num2}/rng={num3}");
			}
		}

		private FrameExtractor(string videoPath, double fpsHint)
		{
			_videoPath = videoPath;
			_fpsHint = ((fpsHint > 0.0) ? fpsHint : 30.0);
		}

		public static FrameExtractor Open(string videoPath, double fpsHint)
		{
			FrameExtractor frameExtractor = new FrameExtractor(videoPath, fpsHint);
			frameExtractor.TotalFrames = ProbeFrameCount(videoPath, fpsHint);
			try
			{
				frameExtractor.OpenCodec();
				AppDebug.LogD($"分批拆帧:顺序解码已就绪(总帧数估 {frameExtractor.TotalFrames})");
				return frameExtractor;
			}
			catch (Exception ex)
			{
				AppDebug.Log($"⚠ MediaCodec 顺序解码不可用({ex.GetType().Name}: {ex.Message.Split('\n')[0]}),回退为逐帧抓取(速度将显著降低)");
			}
			frameExtractor.Dispose();
			frameExtractor.OpenRetriever();
			return frameExtractor;
		}

		public static FrameExtractor OpenRetriever(string videoPath, double fpsHint)
		{
			FrameExtractor frameExtractor = new FrameExtractor(videoPath, fpsHint);
			frameExtractor.TotalFrames = ProbeFrameCount(videoPath, fpsHint);
			frameExtractor.OpenRetriever();
			return frameExtractor;
		}

		public List<BatchFrame> NextBatch(string frameDir, int maxFrames, IProgress<(int pct, string msg)>? progress, int pctBase, int pctRange, CancellationToken ct)
		{
			List<BatchFrame> list = new List<BatchFrame>();
			if (IsEof || maxFrames <= 0)
			{
				return list;
			}
			Directory.CreateDirectory(frameDir);
			try
			{
				if (SequentialMode)
				{
					PumpCodec(frameDir, maxFrames, progress, pctBase, pctRange, ct, list);
				}
				else
				{
					GrabRetriever(frameDir, maxFrames, progress, pctBase, pctRange, ct, list);
				}
			}
			catch
			{
				if (MemoryMode)
				{
					foreach (BatchFrame item in list)
					{
						try
						{
							item.Bmp?.Dispose();
						}
						catch
						{
						}
					}
				}
				throw;
			}
			ReportProgress(progress, _produced, TotalFrames, pctBase, pctRange, force: true);
			if (SequentialMode && _outputDone)
			{
				LogCodecStats();
				IsEof = true;
			}
			if (list.Count == 0)
			{
				IsEof = true;
			}
			return list;
		}

		private void ReportProgress(IProgress<(int pct, string msg)>? progress, int produced, int total, int pctBase, int pctRange, bool force = false)
		{
			try
			{
				if (progress == null)
				{
					return;
				}
				if (!force)
				{
					bool num = produced - _lastReportFrames >= 20;
					bool flag = (double)(Stopwatch.GetTimestamp() - _lastReportTick) * 1000.0 / (double)Stopwatch.Frequency >= 300.0;
					if (!num && !flag)
					{
						return;
					}
				}
				_lastReportFrames = produced;
				_lastReportTick = Stopwatch.GetTimestamp();
				int item = pctBase;
				if (total > 0)
				{
					item = pctBase + (int)(Math.Min(1.0, (double)produced / (double)total) * (double)pctRange);
				}
				progress.Report((item, (total > 0) ? $"拆帧 第{produced}帧/共{total}帧" : $"拆帧 第{produced}帧"));
			}
			catch
			{
			}
		}

		public void Dispose()
		{
			try
			{
				_codec?.Stop();
			}
			catch
			{
			}
			try
			{
				_codec?.Release();
			}
			catch
			{
			}
			try
			{
				_ex?.Dispose();
			}
			catch
			{
			}
			try
			{
				_retriever?.Release();
			}
			catch
			{
			}
			_codec = null;
			_ex = null;
			_retriever = null;
		}

		private void OpenCodec()
		{
			_durUs = ProbeDurationMs(_videoPath) * 1000;
			_ex = new MediaExtractor();
			_ex.SetDataSource(_videoPath);
			int num = -1;
			MediaFormat mediaFormat = null;
			for (int i = 0; i < _ex.TrackCount; i++)
			{
				MediaFormat trackFormat = _ex.GetTrackFormat(i);
				try
				{
					string @string = trackFormat.GetString("mime");
					if (@string != null && @string.StartsWith("video/"))
					{
						num = i;
						mediaFormat = trackFormat;
						break;
					}
				}
				catch
				{
				}
			}
			if (num < 0 || mediaFormat == null)
			{
				throw new InvalidOperationException("找不到视频轨");
			}
			_ex.SelectTrack(num);
			_mat = ProbeColor(_videoPath).Mat;
			string text = mediaFormat.GetString("mime") ?? throw new InvalidOperationException("视频轨没有 mime");
			_codec = MediaCodec.CreateDecoderByType(text) ?? throw new InvalidOperationException("这台设备没有 " + text + " 解码器");
			_codec.Configure(mediaFormat, null, null, MediaCodecConfigFlags.None);
			_codec.Start();
			SequentialMode = true;
		}

		private void PumpCodec(string frameDir, int maxFrames, IProgress<(int pct, string msg)>? progress, int pctBase, int pctRange, CancellationToken ct, List<BatchFrame> list)
		{
			while (!_outputDone && list.Count < maxFrames)
			{
				ct.ThrowIfCancellationRequested();
				JobPause.Wait(ct);
				if (!_inputDone)
				{
					int num = _codec.DequeueInputBuffer(10000L);
					if (num >= 0)
					{
						ByteBuffer inputBuffer = _codec.GetInputBuffer(num);
						int num2 = _ex.ReadSampleData(inputBuffer, 0);
						if (num2 < 0)
						{
							_codec.QueueInputBuffer(num, 0, 0, 0L, MediaCodecBufferFlags.EndOfStream);
							_inputDone = true;
						}
						else
						{
							_codec.QueueInputBuffer(num, 0, num2, _ex.SampleTime, MediaCodecBufferFlags.None);
							_ex.Advance();
						}
					}
				}
				long timestamp = Stopwatch.GetTimestamp();
				long num3 = timestamp;
				int num4 = _codec.DequeueOutputBuffer(_info, 10000L);
				long num5 = Stopwatch.GetTimestamp() - timestamp;
				_ticksDecode += num5;
				long num6 = 0L;
				long num7 = 0L;
				if (num4 == -2)
				{
					try
					{
						_colorFormat = _codec.OutputFormat?.GetInteger("color-format") ?? 0;
					}
					catch
					{
					}
					ProbeDecoderColor();
				}
				else if (num4 != -3 && num4 >= 0)
				{
					bool flag = (_info.Flags & MediaCodecBufferFlags.EndOfStream) != 0;
					long presentationTimeUs = _info.PresentationTimeUs;
					if (_info.Size > 0)
					{
						using Android.Media.Image image = _codec.GetOutputImage(num4);
						if (image == null)
						{
							if (++_noImage >= 3 && _produced == 0)
							{
								throw new InvalidOperationException($"解码器输出取不到 Image(colorFormat={_colorFormat})");
							}
						}
						else
						{
							int width = image.Width;
							int height = image.Height;
							if (width > 0 && height > 0)
							{
								ProbeDecoderColor();
								SKBitmap sKBitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
								timestamp = Stopwatch.GetTimestamp();
								Yuv420ToBgra(image, sKBitmap, width, height, _mat);
								num6 = Stopwatch.GetTimestamp() - timestamp;
								_ticksConv += num6;
								if (MemoryMode)
								{
									list.Add(new BatchFrame(_produced, presentationTimeUs, "", sKBitmap));
								}
								else
								{
									using (sKBitmap)
									{
										timestamp = Stopwatch.GetTimestamp();
										string path = System.IO.Path.Combine(frameDir, FrameFileName(_produced));
										SaveFrame(sKBitmap, path);
										num7 = Stopwatch.GetTimestamp() - timestamp;
										_ticksEncode += num7;
										list.Add(new BatchFrame(_produced, presentationTimeUs, path));
									}
								}
								_produced++;
								_width = width;
								_height = height;
							}
						}
					}
					_codec.ReleaseOutputBuffer(num4, false);
					if (flag)
					{
						_outputDone = true;
					}
					ReportProgress(progress, _produced, TotalFrames, pctBase, pctRange);
				}
				long num8 = Stopwatch.GetTimestamp() - num3 - num5 - num6 - num7;
				if (num8 > 0)
				{
					_ticksOther += num8;
				}
			}
		}

		private void GrabRetriever(string frameDir, int maxFrames, IProgress<(int pct, string msg)>? progress, int pctBase, int pctRange, CancellationToken ct, List<BatchFrame> list)
		{
			int retrieverTotal = _retrieverTotal;
			bool flag = OperatingSystem.IsAndroidVersionAtLeast(28);
			while (list.Count < maxFrames && _srcIndex < retrieverTotal)
			{
				ct.ThrowIfCancellationRequested();
				JobPause.Wait(ct);
				int num = _srcIndex++;
				long num2 = ((_pts != null && _pts.Count > num) ? _pts[num] : ((long)Math.Round((double)num * 1000000.0 / _fpsHint)));
				Bitmap bitmap = null;
				try
				{
					if (flag && _byIndex)
					{
						try
						{
							bitmap = _retriever.GetFrameAtIndex(num);
						}
						catch
						{
							bitmap = null;
						}
					}
					if (bitmap == null)
					{
						bitmap = _retriever.GetFrameAtTime(num2, Option.Closest);
					}
				}
				catch (Exception ex)
				{
					AppDebug.Log($"⚠ 第 {num} 帧取图失败: {ex.Message}");
				}
				if (bitmap == null)
				{
					continue;
				}
				using (bitmap)
				{
					using MemoryStream memoryStream = new MemoryStream();
					bitmap.Compress(Bitmap.CompressFormat.Jpeg, 95, memoryStream);
					string path = System.IO.Path.Combine(frameDir, FrameFileName(_produced));
					File.WriteAllBytes(path, memoryStream.ToArray());
					list.Add(new BatchFrame(_produced, num2, path));
					_produced++;
				}
				ReportProgress(progress, _produced, retrieverTotal, pctBase, pctRange);
			}
		}

		private void OpenRetriever()
		{
			double num = (double)ProbeDurationMs(_videoPath) / 1000.0;
			_pts = ReadSortedPts(_videoPath);
			_retriever = new MediaMetadataRetriever();
			_retriever.SetDataSource(_videoPath);
			bool flag = (_byIndex = OperatingSystem.IsAndroidVersionAtLeast(28));
			int result = 0;
			if (flag)
			{
				string text = _retriever.ExtractMetadata(MetadataKey.VideoFrameCount);
				if (text != null)
				{
					int.TryParse(text, out result);
				}
			}
			_retrieverTotal = ((result > 0) ? result : ((_pts.Count > 1) ? _pts.Count : Math.Max(1, (int)Math.Round(num * _fpsHint))));
			TotalFrames = _retrieverTotal;
			SequentialMode = false;
			AppDebug.LogD($"逐帧抓取模式: {num:0.#}s, 样本 {_pts.Count} 个 PTS, 帧数 {_retrieverTotal} (fps≈{_fpsHint:0.#}, " + (_byIndex ? "逐帧精确 GetFrameAtIndex" : "GetFrameAtTime(Closest)") + ")");
		}

		private void LogCodecStats()
		{
			if (!_statsLogged)
			{
				_statsLogged = true;
				double num = ms(_ticksDecode);
				double num2 = ms(_ticksConv);
				double num3 = ms(_ticksEncode);
				double num4 = ms(_ticksOther);
				AppDebug.LogD($"顺序解码完成: {_produced} 帧,{_width}×{_height}(colorFormat={_colorFormat}) | 解码 {num / 1000.0:0.##}s / YUV→RGB {num2 / 1000.0:0.##}s / 帧编码{".jpg"} {num3 / 1000.0:0.##}s / 其它 {num4 / 1000.0:0.##}s");
			}
			static double ms(long ticks)
			{
				return (double)ticks * 1000.0 / (double)Stopwatch.Frequency;
			}
		}
	}

	internal readonly struct ColorMat
	{
		public readonly int Yk;

		public readonly int Yo;

		public readonly int Rv;

		public readonly int Gu;

		public readonly int Gv;

		public readonly int Bu;

		public readonly int Yr;

		public readonly int Yg;

		public readonly int Yb;

		public readonly int Yo2;

		public readonly int Ur;

		public readonly int Ug;

		public readonly int Ub;

		public readonly int Vr;

		public readonly int Vg;

		public readonly int Vb;

		public readonly int Standard;

		public readonly int Transfer;

		public readonly int Range;

		public readonly string Name;

		public static readonly ColorMat Default = new ColorMat(bt709: false, full: false, 2, 3, 2);

		private ColorMat(bool bt709, bool full, int std, int trc, int rng)
		{
			double num = (bt709 ? 0.2126 : 0.299);
			double num2 = (bt709 ? 0.0722 : 0.114);
			double num3 = 1.0 - num - num2;
			double num4 = (full ? 1.0 : 1.1643835616438356);
			double num5 = (full ? 1.0 : 1.1383928571428572);
			Yo = ((!full) ? 16 : 0);
			Yk = (int)Math.Round(num4 * 256.0);
			Rv = (int)Math.Round(2.0 * (1.0 - num) * num5 * 256.0);
			Gu = (int)Math.Round(2.0 * (1.0 - num2) * num2 / num3 * num5 * 256.0);
			Gv = (int)Math.Round(2.0 * (1.0 - num) * num / num3 * num5 * 256.0);
			Bu = (int)Math.Round(2.0 * (1.0 - num2) * num5 * 256.0);
			double num6 = (full ? 255.0 : 219.0) * 256.0 / 255.0;
			double num7 = (full ? 255.0 : 224.0) * 256.0 / 255.0;
			Yo2 = ((!full) ? 16 : 0);
			Yr = (int)Math.Round(num * num6);
			Yg = (int)Math.Round(num3 * num6);
			Yb = (int)Math.Round(num2 * num6);
			Ur = (int)Math.Round((0.0 - num) / (2.0 * (1.0 - num2)) * num7);
			Ug = (int)Math.Round((0.0 - num3) / (2.0 * (1.0 - num2)) * num7);
			Ub = (int)Math.Round(0.5 * num7);
			Vr = (int)Math.Round(0.5 * num7);
			Vg = (int)Math.Round((0.0 - num3) / (2.0 * (1.0 - num)) * num7);
			Vb = (int)Math.Round((0.0 - num2) / (2.0 * (1.0 - num)) * num7);
			Standard = std;
			Transfer = trc;
			Range = rng;
			Name = (bt709 ? "BT.709" : "BT.601") + (full ? "/full" : "/limited");
		}

		public static ColorMat? FromTags(int std, int trc, int rng, int longSide)
		{
			if (trc == 6 || trc == 7)
			{
				return null;
			}
			if (std != 0 && std != 1 && std != 2 && std != 4)
			{
				return null;
			}
			return new ColorMat(std switch
			{
				0 => longSide >= 720, 
				1 => true, 
				_ => false, 
			}, rng == 1, std, trc, rng);
		}

		public void ApplyTags(MediaFormat f)
		{
			if (Standard != 0)
			{
				f.SetInteger("color-standard", Standard);
			}
			if (Transfer != 0)
			{
				f.SetInteger("color-transfer", Transfer);
			}
			if (Range != 0)
			{
				f.SetInteger("color-range", Range);
			}
		}
	}

	public sealed class FrameEncodeSession : IDisposable
	{
		private MediaCodec? _encoder;

		private MediaMuxer? _muxer;

		private MediaExtractor? _audioEx;

		private int _audioSrcTrack = -1;

		private int _audioTrackIndex = -1;

		private bool _muxerStarted;

		private bool _semiPlanar;

		private bool _ok;

		private bool _skipFirst;

		private int _colorFormat;

		private int _w;

		private int _h;

		private int _trackIndex = -1;

		private int _fps;

		private readonly FrameTimebaseState _timebase;

		private int _tailHoldFrames;

		private readonly MediaCodec.BufferInfo _bufferInfo = new MediaCodec.BufferInfo();

		private readonly string _output;

		private ColorMat _mat = ColorMat.Default;

		private string _colorOrigin = "没有源文件";

		private bool _resizeLogged;

		private int _skippedFrames;

		private bool _disposed;

		public int FedFrames { get; private set; }

		public int SkippedFrames => _skippedFrames;

		public long VideoEndUs => _timebase.EndUs;

		/// <summary>Finish 时按时间轴补入的“重复末帧”数量（为让 MP4 容器精确收在应有时长）。</summary>
		public int TailHoldFrames => _tailHoldFrames;

		/// <summary>实际写入编码器的输出帧数 = 正常喂入帧 + 尾部保持补帧。</summary>
		public int OutputFrames => FedFrames + _tailHoldFrames;

		public string AudioNote { get; private set; } = "未提供源文件路径,输出视频不含音频";

		private FrameEncodeSession(string output, double fps, double fpsTimeline)
		{
			_output = output;
			_fps = Math.Max(1, (int)fps);
			_timebase = new FrameTimebaseState(fpsTimeline, _fps);
			_skipFirst = true;
		}

		public static FrameEncodeSession Open(string firstFrame, string output, double fps, bool highQuality, string? audioSource, int rotationDegrees, CancellationToken ct, double fpsTimeline = 0.0, (int Std, int Trc, int Rng) decodedTags = default((int Std, int Trc, int Rng)))
		{
			FrameEncodeSession frameEncodeSession = new FrameEncodeSession(output, fps, fpsTimeline);
			try
			{
				frameEncodeSession.OpenCore(firstFrame, highQuality, audioSource, rotationDegrees, ct, decodedTags);
				return frameEncodeSession;
			}
			catch
			{
				frameEncodeSession.Dispose();
				throw;
			}
		}

		private void OpenCore(string firstFrame, bool highQuality, string? audioSource, int rotationDegrees, CancellationToken ct, (int Std, int Trc, int Rng) decodedTags)
		{
			using Bitmap bitmap = BitmapFactory.DecodeFile(firstFrame);
			if (bitmap == null)
			{
				throw new InvalidOperationException("首帧解码失败");
			}
			_w = bitmap.Width - bitmap.Width % 2;
			_h = bitmap.Height - bitmap.Height % 2;
			if (!string.IsNullOrEmpty(audioSource))
			{
				(ColorMat Mat, string Tags) tuple = ProbeColor(audioSource, announce: true, decodedTags);
				ColorMat item = tuple.Mat;
				string item2 = tuple.Tags;
				_mat = item;
				_colorOrigin = item2;
			}
			_encoder = MediaCodec.CreateEncoderByType("video/avc");
			List<(string, int)> list = new List<(string, int)>();
			bool semiPlanar;
			int num = PickColorFormat(_encoder, out semiPlanar);
			list.Add((null, num));
			list.Add((null, (num == 21) ? 19 : 21));
			string text = FindSoftwareAvcEncoder();
			if (text != null)
			{
				list.Add((text, num));
			}
			_colorFormat = num;
			_semiPlanar = num != 19;
			bool skipFirst = false;
			double value = 0.0;
			_muxer = new MediaMuxer(_output, MuxerOutputType.Mpeg4);
			for (int i = 0; i < list.Count; i++)
			{
				string item3 = list[i].Item1;
				_colorFormat = list[i].Item2;
				_semiPlanar = _colorFormat != 19;
				skipFirst = false;
				if (i > 0)
				{
					AppDebug.Log((item3 == null) ? $"↻ 换颜色格式 {_colorFormat}({(_semiPlanar ? "NV12" : "I420")})重建编码器重试" : ("↻ 硬件编码器不支持当前配置,改用软件编码器 " + item3 + "(速度明显下降,但可完成导出)"));
					try
					{
						_encoder.Stop();
					}
					catch
					{
					}
					try
					{
						_encoder.Release();
					}
					catch
					{
					}
					_encoder = ((item3 == null) ? MediaCodec.CreateEncoderByType("video/avc") : MediaCodec.CreateByCodecName(item3));
				}
				int num2 = TargetBitrate(_w, _h, _fps, highQuality);
				MediaFormat mediaFormat = MediaFormat.CreateVideoFormat("video/avc", _w, _h);
				mediaFormat.SetInteger("color-format", _colorFormat);
				mediaFormat.SetInteger("bitrate", num2);
				mediaFormat.SetInteger("frame-rate", _fps);
				mediaFormat.SetInteger("i-frame-interval", 1);
				string value2 = "厂商默认";
				try
				{
					MediaCodecInfo.EncoderCapabilities encoderCapabilities = _encoder.CodecInfo?.GetCapabilitiesForType("video/avc")?.EncoderCapabilities;
					if (encoderCapabilities != null)
					{
						bool flag = SafeBitrateModeSupported(encoderCapabilities, BitrateMode.Cq);
						mediaFormat.SetInteger("bitrate-mode", 1);
						value2 = "VBR" + (flag ? "(本机硬编支持 CQ,暂未启用:待真机 A/B)" : "(本机不支持 CQ)");
					}
				}
				catch (Exception ex)
				{
					value2 = "VBR 设置失败:" + ex.GetType().Name;
				}
				AppDebug.LogD($"编码参数: {_w}×{_h} @{_fps}fps · 颜色格式 {_colorFormat}({(_semiPlanar ? "NV12 半平面" : "I420 平面")}) · {(double)num2 / 1000000.0:0.#} Mbps · {value2}{(highQuality ? "(高质量)" : "")}{((i > 0) ? $"(第 {i + 1} 次尝试)" : "")} · 色彩 {_mat.Name} · {_colorOrigin}");
				_encoder.Configure(mediaFormat, null, null, MediaCodecConfigFlags.Encode);
				_encoder.Start();
				string text2 = "?";
				try
				{
					text2 = _encoder.CodecInfo?.Name ?? "?";
				}
				catch
				{
				}
				string text3 = "(能力查询不可用)";
				try
				{
					MediaCodecInfo.VideoCapabilities videoCapabilities = _encoder.CodecInfo?.GetCapabilitiesForType("video/avc")?.VideoCapabilities;
					if (videoCapabilities != null)
					{
						double num3 = _fps;
						text3 = $"尺寸 {_w}×{_h} " + (videoCapabilities.IsSizeSupported(_w, _h) ? "支持" : "不支持") + $" · {_w}×{_h}@{num3:0.#}fps " + (videoCapabilities.AreSizeAndRateSupported(_w, _h, num3) ? "支持" : "不支持");
					}
				}
				catch (Exception ex2)
				{
					text3 = "(能力查询抛异常: " + ex2.GetType().Name + ")";
				}
				AppDebug.LogD("编码器 " + text2 + " · " + text3);
				try
				{
					using Bitmap bitmap2 = DecodeToSize(firstFrame, _w, _h);
					if (bitmap2 != null)
					{
						int num4 = _encoder.DequeueInputBuffer(500000L);
						if (num4 >= 0)
						{
							byte[] array = (_semiPlanar ? BitmapToNv12(bitmap2, _w, _h, _mat) : BitmapToI420(bitmap2, _w, _h, _mat));
							ByteBuffer inputBuffer = _encoder.GetInputBuffer(num4);
							inputBuffer.Clear();
							if (array.Length <= inputBuffer.Capacity())
							{
								inputBuffer.Put(array, 0, array.Length);
								_encoder.QueueInputBuffer(num4, 0, array.Length, 0L, MediaCodecBufferFlags.None);
								skipFirst = true;
							}
						}
					}
				}
				catch (Exception ex3)
				{
					AppDebug.Log("⚠ 提交首帧失败(继续等待编码器输出格式): " + ex3.Message);
				}
				long timestamp = Stopwatch.GetTimestamp();
				double num5 = 0.0;
				double num6 = -100.0;
				while (!_muxerStarted)
				{
					ct.ThrowIfCancellationRequested();
					MediaCodecInfoState mediaCodecInfoState = (MediaCodecInfoState)_encoder.DequeueOutputBuffer(_bufferInfo, 50000L);
					if (mediaCodecInfoState == MediaCodecInfoState.OutputFormatChanged)
					{
						MediaFormat outputFormat = _encoder.OutputFormat;
						try
						{
							_mat.ApplyTags(outputFormat);
						}
						catch (Exception ex4)
						{
							AppDebug.LogD("写色彩轨道标签失败:" + ex4.GetType().Name);
						}
						try
						{
							_trackIndex = outputFormat.GetInteger("muxer-track");
						}
						catch
						{
							_trackIndex = -1;
						}
						if (_trackIndex < 0)
						{
							_trackIndex = _muxer.AddTrack(outputFormat);
						}
						if (_trackIndex < 0)
						{
							throw new InvalidOperationException("无法获取 muxer track");
						}
						if (rotationDegrees != 0)
						{
							try
							{
								_muxer.SetOrientationHint(rotationDegrees);
								AppDebug.LogD($"已写入旋转标记 {rotationDegrees}°");
							}
							catch (Exception ex5)
							{
								AppDebug.Log("⚠ 写旋转标记失败(" + ex5.Message + "),成片方向可能与源不一致");
							}
						}
						if (!string.IsNullOrEmpty(audioSource))
						{
							try
							{
								_audioEx = new MediaExtractor();
								_audioEx.SetDataSource(audioSource);
								for (int j = 0; j < _audioEx.TrackCount; j++)
								{
									MediaFormat trackFormat = _audioEx.GetTrackFormat(j);
									string text4 = null;
									try
									{
										text4 = trackFormat.GetString("mime");
									}
									catch
									{
									}
									if (text4 == null || !text4.StartsWith("audio/"))
									{
										continue;
									}
									_audioSrcTrack = j;
									int num7 = 0;
									int num8 = 0;
									try
									{
										num7 = trackFormat.GetInteger("sample-rate");
									}
									catch
									{
									}
									try
									{
										num8 = trackFormat.GetInteger("channel-count");
									}
									catch
									{
									}
									MediaFormat mediaFormat2 = MediaFormat.CreateAudioFormat(text4, num7, num8);
									int value3 = 0;
									try
									{
										ByteBuffer byteBuffer = trackFormat.GetByteBuffer("csd-0");
										if (byteBuffer != null)
										{
											byteBuffer.Rewind();
											int num9 = byteBuffer.Remaining();
											byte[] array2 = new byte[num9];
											byteBuffer.Get(array2, 0, num9);
											mediaFormat2.SetByteBuffer("csd-0", ByteBuffer.Wrap(array2));
											value3 = num9;
										}
									}
									catch (Exception ex6)
									{
										AppDebug.Log("读 csd-0 失败: " + ex6.Message);
									}
									_audioTrackIndex = _muxer.AddTrack(mediaFormat2);
									AudioNote = $"直通 {text4} {num7}Hz {num8}声道 csd-0={value3}字节";
									AppDebug.LogD($"音频轨已加入(直通): {text4} {num7}Hz {num8}声道 csd-0={value3}字节");
									break;
								}
								if (_audioTrackIndex < 0)
								{
									AudioNote = "源文件没有音频轨(无声)";
									AppDebug.Log("源文件不含音频轨,输出视频将不含音频");
									_audioEx.Dispose();
									_audioEx = null;
								}
							}
							catch (Exception ex7)
							{
								AudioNote = $"源音频无法直通进 MP4({ex7.GetType().Name}: {ex7.Message.Split('\n')[0]})";
								AppDebug.Log($"⚠ 源音频无法直通进 MP4({ex7.GetType().Name}: {ex7.Message.Split('\n')[0]}),成片将不含音频");
								try
								{
									_audioEx?.Dispose();
								}
								catch
								{
								}
								_audioEx = null;
								_audioTrackIndex = -1;
							}
						}
						_muxer.Start();
						_muxerStarted = true;
						break;
					}
					if (mediaCodecInfoState != MediaCodecInfoState.TryAgainLater && mediaCodecInfoState != MediaCodecInfoState.OutputBuffersChanged && mediaCodecInfoState >= (MediaCodecInfoState)0)
					{
						_encoder.ReleaseOutputBuffer((int)mediaCodecInfoState, false);
					}
					num5 = (double)(Stopwatch.GetTimestamp() - timestamp) / (double)Stopwatch.Frequency;
					if (num5 - num6 >= 3.0)
					{
						num6 = num5;
						AppDebug.Log($"等待编码器输出格式…已 {num5:0.#} 秒(属正常现象,设备首次硬件编码较慢)");
					}
					if (num5 > 12.0)
					{
						break;
					}
				}
				if (_muxerStarted)
				{
					value = num5;
					break;
				}
				if (i + 1 < list.Count)
				{
					AppDebug.Log($"⚠ 等待编码器输出格式超时(约 {num5:0.#} 秒)→ 自动尝试下一种编码配置");
				}
			}
			if (!_muxerStarted)
			{
				string value4 = "?";
				string value5 = "?";
				try
				{
					value4 = _encoder.CodecInfo?.Name ?? "?";
				}
				catch
				{
				}
				try
				{
					MediaCodecInfo.CodecCapabilities codecCapabilities = _encoder.CodecInfo?.GetCapabilitiesForType("video/avc");
					if (codecCapabilities?.ColorFormats != null)
					{
						value5 = string.Join(",", codecCapabilities.ColorFormats);
					}
				}
				catch
				{
				}
				throw new InvalidOperationException($"编码器等了 12 秒仍没有输出格式,无法合帧({_w}×{_h} @{_fps}fps,颜色格式 {_colorFormat})。编码器 {value4},上报支持的颜色格式 [{value5}]。" + "通常为设备的硬件编码器不支持该「尺寸 / 帧率 / 颜色格式」组合 —— 可调小处理分辨率上限,或关闭补帧(降低输出帧率)后重试");
			}
			AppDebug.LogD($"muxer 就绪 track={_trackIndex}(等编码器格式 {value:0.##} 秒)");
			_skipFirst = skipFirst;
			_timebase.Reset();
			if (skipFirst)
			{
				_timebase.NoteAlreadyQueuedFirst(0L);
			}
		}

		public void FeedBatch(IReadOnlyList<string> frames, IReadOnlyList<double>? durations, CancellationToken ct)
		{
			int num = BeginBatch(frames.Count, durations);
			if (num >= frames.Count)
			{
				return;
			}
			for (int i = num; i < frames.Count; i++)
			{
				ct.ThrowIfCancellationRequested();
				Bitmap target = DecodeToSize(frames[i], _w, _h);
				try
				{
					if (target == null)
					{
						SkipFrame(durations, i, "读不出这一帧图像");
						continue;
					}
					int i2 = i;
					FeedFrame(() => (!_semiPlanar) ? BitmapToI420(target, _w, _h, _mat) : BitmapToNv12(target, _w, _h, _mat), durations, i2);
				}
				finally
				{
					if (target != null)
					{
						((IDisposable)target).Dispose();
					}
				}
			}
		}

		public void FeedFrames(IReadOnlyList<SKBitmap?> frames, IReadOnlyList<double>? durations, CancellationToken ct)
		{
			int num = BeginBatch(frames.Count, durations);
			if (num >= frames.Count)
			{
				if (num > 0)
				{
					frames[0]?.Dispose();
				}
				return;
			}
			if (num > 0)
			{
				frames[0]?.Dispose();
			}
			int i = num;
			try
			{
				for (; i < frames.Count; i++)
				{
					ct.ThrowIfCancellationRequested();
					SKBitmap bmp = frames[i];
					if (bmp == null)
					{
						SkipFrame(durations, i, "上游没交出这一帧");
						continue;
					}
					int width = bmp.Width;
					int height = bmp.Height;
					int i2 = i;
					if (width != _w || height != _h)
					{
						if (!_resizeLogged)
						{
							_resizeLogged = true;
							AppDebug.Log($"直通帧尺寸 {width}×{height} ≠ 编码 {_w}×{_h} → 缩放到编码尺寸(只报一次)");
						}
						SKBitmap scaled = ScaleTo(bmp, _w, _h);
						try
						{
							bmp.Dispose();
							FeedFrame(() => _encoderScratch = SkiaToYuv420(scaled, _semiPlanar, _mat, _encoderScratch), durations, i2);
						}
						finally
						{
							if (scaled != null)
							{
								((IDisposable)scaled).Dispose();
							}
						}
						continue;
					}
					using (bmp)
					{
						FeedFrame(() => _encoderScratch = SkiaToYuv420(bmp, _semiPlanar, _mat, _encoderScratch), durations, i2);
					}
				}
			}
			finally
			{
				for (int j = i; j < frames.Count; j++)
				{
					try
					{
						frames[j]?.Dispose();
					}
					catch
					{
					}
				}
			}
		}

		private static SKBitmap ScaleTo(SKBitmap src, int w, int h)
		{
			SKBitmap sKBitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
			using SKCanvas sKCanvas = new SKCanvas(sKBitmap);
			sKCanvas.DrawBitmap(src, new SKRect(0f, 0f, w, h), new SKPaint
			{
				FilterQuality = SKFilterQuality.High
			});
			sKCanvas.Flush();
			return sKBitmap;
		}

		private int BeginBatch(int count, IReadOnlyList<double>? durations)
		{
			if (count == 0)
			{
				return int.MaxValue;
			}
			if (_skipFirst)
			{
				_skipFirst = false;
				FedFrames = 1;
				_timebase.BeginAfterFirstAlreadyQueued(durations);
				return 1;
			}
			return 0;
		}

		private void SkipFrame(IReadOnlyList<double>? durations, int i, string why)
		{
			_timebase.Skip(durations, i);
			_skippedFrames++;
			if (_skippedFrames == 1)
			{
				AppDebug.Log($"⚠ 第 {i + 1} 帧没能喂进编码器({why}):已按时长跳过,保证成片时长不错(只报第一次)");
			}
		}

		private byte[]? _encoderScratch;
		private bool _reportedPlanar;

		internal bool CanFeedPlanar(int width, int height) =>
			!_skipFirst && width == _w && height == _h && _mat.Name == ColorMat.Default.Name;

		// ALH 输出按 I420 连续排列。直接在 MediaCodec 输入缓冲写入，NV12 仅需交错 UV。
		internal void FeedPlanar(byte[] planes, int offset, double duration, CancellationToken ct)
		{
			ct.ThrowIfCancellationRequested();
			if (!_reportedPlanar)
			{
				_reportedPlanar = true;
				AppDebug.LogD("ALH Frame YUV420 直通编码 " + (_semiPlanar ? "NV12" : "I420"));
			}
			FeedFrame(() => planes, new[] { duration }, 0, offset);
		}

		private void FeedFrame(Func<byte[]> toYuv, IReadOnlyList<double>? durations, int i, int planarOffset = -1)
		{
			int num = -1;
			long timestamp = Stopwatch.GetTimestamp();
			while (num < 0)
			{
				num = _encoder.DequeueInputBuffer(20000L);
				if (num >= 0)
				{
					break;
				}
				while (true)
				{
					MediaCodecInfoState mediaCodecInfoState = (MediaCodecInfoState)_encoder.DequeueOutputBuffer(_bufferInfo, 0L);
					if (mediaCodecInfoState == MediaCodecInfoState.TryAgainLater)
					{
						break;
					}
					if (mediaCodecInfoState != MediaCodecInfoState.OutputFormatChanged && mediaCodecInfoState >= (MediaCodecInfoState)0)
					{
						ByteBuffer outputBuffer = _encoder.GetOutputBuffer((int)mediaCodecInfoState);
						if (_bufferInfo.Size > 0 && _muxerStarted)
						{
							_muxer.WriteSampleData(_trackIndex, outputBuffer, _bufferInfo);
						}
						_encoder.ReleaseOutputBuffer((int)mediaCodecInfoState, false);
					}
				}
				if ((double)(Stopwatch.GetTimestamp() - timestamp) / (double)Stopwatch.Frequency > 5.0)
				{
					throw new InvalidOperationException($"编码器 5 秒拿不到输入缓冲(已喂 {FedFrames} 帧)");
				}
			}
			ByteBuffer inputBuffer = _encoder.GetInputBuffer(num);
			byte[] array = toYuv();
			inputBuffer.Clear();
			int num2 = inputBuffer.Capacity();
			int luma = checked(_w * _h);
			int size = planarOffset < 0 ? array.Length : checked(luma * 3 / 2);
			int offset = Math.Max(0, planarOffset);
			if (size > num2 || offset > array.Length - size)
				throw new InvalidOperationException($"编码器输入缓冲不足(需 {size} 字节,仅 {num2})—— {_w}×{_h} 颜色格式 {_colorFormat}");
			if (planarOffset >= 0 && _semiPlanar)
			{
				inputBuffer.Put(array, offset, luma);
				int u = offset + luma;
				int v = u + luma / 4;
				var uv = _encoderScratch ??= new byte[size];
				for (int k = 0; k < luma / 4; k++)
				{
					uv[2 * k] = array[u + k];
					uv[2 * k + 1] = array[v + k];
				}
				inputBuffer.Put(uv, 0, luma / 2);
			}
			else inputBuffer.Put(array, offset, size);
			long ptsUs = _timebase.PeekNextPtsUs();
			_encoder.QueueInputBuffer(num, 0, size, ptsUs, MediaCodecBufferFlags.None);
			_timebase.Commit(durations, i);
			while (true)
			{
				MediaCodecInfoState mediaCodecInfoState2 = (MediaCodecInfoState)_encoder.DequeueOutputBuffer(_bufferInfo, 0L);
				if (mediaCodecInfoState2 == MediaCodecInfoState.TryAgainLater)
				{
					break;
				}
				if (mediaCodecInfoState2 == MediaCodecInfoState.OutputFormatChanged)
				{
					if (!_muxerStarted)
					{
						_trackIndex = _encoder.OutputFormat.GetInteger("muxer-track");
						try
						{
							_mat.ApplyTags(_encoder.OutputFormat);
						}
						catch
						{
						}
						_muxer.AddTrack(_encoder.OutputFormat);
						_muxer.Start();
						_muxerStarted = true;
						AudioNote = "编码中途才建轨,音频轨来不及加入(无声)";
					}
				}
				else if (mediaCodecInfoState2 >= (MediaCodecInfoState)0)
				{
					ByteBuffer outputBuffer2 = _encoder.GetOutputBuffer((int)mediaCodecInfoState2);
					if (_bufferInfo.Size > 0 && _muxerStarted)
					{
						_muxer.WriteSampleData(_trackIndex, outputBuffer2, _bufferInfo);
					}
					_encoder.ReleaseOutputBuffer((int)mediaCodecInfoState2, false);
				}
			}
			FedFrames++;
		}

		/// <summary>把编码器已排队的输出非阻塞写进 muxer(尾部补帧等待输入缓冲时防止输出缓冲反压)。</summary>
		private void DrainEncoderOutputsNonBlocking()
		{
			while (true)
			{
				MediaCodecInfoState state = (MediaCodecInfoState)_encoder.DequeueOutputBuffer(_bufferInfo, 0L);
				if (state == MediaCodecInfoState.TryAgainLater)
				{
					break;
				}
				if (state >= (MediaCodecInfoState)0)
				{
					ByteBuffer outputBuffer = _encoder.GetOutputBuffer((int)state);
					if (_bufferInfo.Size > 0 && _muxerStarted)
					{
						_muxer.WriteSampleData(_trackIndex, outputBuffer, _bufferInfo);
					}
					_encoder.ReleaseOutputBuffer((int)state, false);
				}
			}
		}

		private int DequeueInputForTail(long timeoutMs)
		{
			long deadline = Environment.TickCount64 + Math.Max(1L, timeoutMs);
			while (true)
			{
				int idx = _encoder.DequeueInputBuffer(20000L);
				if (idx >= 0)
				{
					return idx;
				}
				DrainEncoderOutputsNonBlocking();
				if (Environment.TickCount64 >= deadline)
				{
					return -1;
				}
			}
		}

		public void Finish(string? lastFrame, CancellationToken ct)
		{
			long presentationUs = _timebase.EndUs;
			List<long> tailPlan = _timebase.PlanTailHold();
			try
			{
				if (tailPlan.Count == 0)
				{
					if (_timebase.QueuedFrames > 0)
					{
						AppDebug.LogD($"尾部保持: 末帧 {_timebase.LastQueuedPtsUs / 1000000.0:0.####}s 起保持 {_timebase.TailHoldUs / 1000.0:0.#}ms,与上一间隔({_timebase.PrevDeltaUs / 1000.0:0.#}ms)一致,无需补帧(容器时长目标 {presentationUs / 1000000.0:0.###} 秒)");
					}
				}
				else if (string.IsNullOrEmpty(lastFrame) || _timebase.QueuedFrames <= 0)
				{
					AppDebug.Log($"⚠ 缺少尾部保持参考帧(末帧需保持 {_timebase.TailHoldUs / 1000.0:0.#}ms,应补 {tailPlan.Count} 帧):成片末尾时长可能偏差");
				}
				else
				{
					using Bitmap bitmap = DecodeToSize(lastFrame, _w, _h);
					if (bitmap == null)
					{
						AppDebug.Log("⚠ 尾部保持参考帧解码失败:成片末帧将按上一自然间隔收尾,时长可能与源片有偏差");
					}
					else
					{
						byte[] array = (_semiPlanar ? BitmapToNv12(bitmap, _w, _h, _mat) : BitmapToI420(bitmap, _w, _h, _mat));
						int queued = 0;
						for (int t = 0; t < tailPlan.Count; t++)
						{
							int num = DequeueInputForTail(500L);
							if (num < 0)
							{
								break;
							}
							ByteBuffer inputBuffer = _encoder.GetInputBuffer(num);
							inputBuffer.Clear();
							int num2 = Math.Min(array.Length, inputBuffer.Capacity());
							inputBuffer.Put(array, 0, num2);
							_encoder.QueueInputBuffer(num, 0, num2, tailPlan[t], MediaCodecBufferFlags.None);
							DrainEncoderOutputsNonBlocking();
							queued++;
							_tailHoldFrames++;
						}
						string ptsText = "";
						for (int t = 0; t < tailPlan.Count; t++)
						{
							ptsText += ((t > 0) ? "/" : "") + (tailPlan[t] / 1000000.0).ToString("0.####") + "s";
						}
						if (queued == tailPlan.Count)
						{
							AppDebug.LogD($"尾部保持: 末帧 {_timebase.LastQueuedPtsUs / 1000000.0:0.####}s 起应保持 {_timebase.TailHoldUs / 1000.0:0.#}ms(时间轴 {_timebase.TimelineFps:0.###}fps) → 已补 {queued} 帧重复末帧 PTS [{ptsText}],容器时长目标 {presentationUs / 1000000.0:0.###} 秒");
						}
						else
						{
							AppDebug.Log($"⚠ 尾部保持只排入 {queued}/{tailPlan.Count} 帧(PTS [{ptsText}]):编码器输入缓冲不足,成片末尾时长可能偏差");
						}
					}
				}
			}
			catch (Exception ex)
			{
				AppDebug.Log("⚠ 尾部保持补帧失败(成片末尾时长可能偏差): " + ex.Message);
			}
			if (_audioEx != null && _audioTrackIndex >= 0)
			{
				int num3 = WriteAudioSamples(_muxer, _audioTrackIndex, _audioEx, _audioSrcTrack, presentationUs, ct);
				AudioNote = ((num3 > 0) ? $"{AudioNote} · {num3} 个样本" : (AudioNote + " · ⚠ 一个样本都没读到(无声)"));
				AppDebug.LogD($"音频直通:写入 {num3} 个样本(截到画面长度 {(double)presentationUs / 1000000.0:0.###} 秒)");
			}
			try
			{
				_audioEx?.Dispose();
			}
			catch
			{
			}
			_audioEx = null;
			int num4 = DequeueInputForTail(500L);
			if (num4 >= 0)
			{
				using ByteBuffer byteBuffer = _encoder.GetInputBuffer(num4);
				byteBuffer?.Clear();
				_encoder.QueueInputBuffer(num4, 0, 0, presentationUs, MediaCodecBufferFlags.EndOfStream);
			}
			long timestamp = Stopwatch.GetTimestamp();
			bool flag = false;
			while (!flag)
			{
				MediaCodecInfoState mediaCodecInfoState = (MediaCodecInfoState)_encoder.DequeueOutputBuffer(_bufferInfo, 100000L);
				if (mediaCodecInfoState == MediaCodecInfoState.OutputFormatChanged)
				{
					continue;
				}
				if (mediaCodecInfoState == MediaCodecInfoState.TryAgainLater)
				{
					if ((double)(Stopwatch.GetTimestamp() - timestamp) / (double)Stopwatch.Frequency > 20.0)
					{
						AppDebug.Log($"⚠ 清空编码器缓冲超时 20 秒仍未见 EOS,可能少最后几帧({_w}×{_h})");
						break;
					}
				}
				else if (mediaCodecInfoState >= (MediaCodecInfoState)0)
				{
					ByteBuffer outputBuffer = _encoder.GetOutputBuffer((int)mediaCodecInfoState);
					if (_bufferInfo.Size > 0 && _muxerStarted)
					{
						_muxer.WriteSampleData(_trackIndex, outputBuffer, _bufferInfo);
					}
					bool num5 = (_bufferInfo.Flags & MediaCodecBufferFlags.EndOfStream) != 0;
					_encoder.ReleaseOutputBuffer((int)mediaCodecInfoState, false);
					if (num5)
					{
						flag = true;
					}
				}
			}
			if (!flag)
			{
				AppDebug.Log("⚠ 未见编码器 EOS 标志,成片结尾可能不完整");
			}
			if (_muxerStarted)
			{
				_muxer.Stop();
			}
			_ok = true;
			try
			{
				ProbeExportedColor();
			}
			catch (Exception ex2)
			{
				AppDebug.Log("⚠ 回读成片色彩标签失败(成片已保留):" + ex2.GetType().Name + ": " + ex2.Message.Split('\n')[0]);
			}
			AppDebug.Log("合帧完成");
		}

		private void ProbeExportedColor()
		{
			if (_mat.Standard != 0 || _mat.Transfer != 0 || _mat.Range != 0)
			{
				ReadColorTags(_output, out var std, out var trc, out var rng, out var _);
				if (std == _mat.Standard && trc == _mat.Transfer && rng == _mat.Range)
				{
					AppDebug.LogD($"成片色彩标签回读一致(std={std},trc={trc},rng={rng})");
				}
				else
				{
					AppDebug.Log($"⚠ 成片色彩标签没写全(成片读到 std={std}/trc={trc}/rng={rng},本该是 {_mat.Standard}/{_mat.Transfer}/{_mat.Range}):播放器可能按默认色彩解,画面会偏色");
				}
			}
		}

		public void Dispose()
		{
			if (_disposed)
			{
				return;
			}
			_disposed = true;
			try
			{
				_audioEx?.Dispose();
			}
			catch
			{
			}
			try
			{
				_muxer?.Release();
			}
			catch
			{
			}
			try
			{
				_encoder?.Stop();
			}
			catch
			{
			}
			try
			{
				_encoder?.Release();
			}
			catch
			{
			}
			ReleasePixelScratch();
			if (_ok)
			{
				return;
			}
			try
			{
				if (File.Exists(_output))
				{
					File.Delete(_output);
				}
			}
			catch
			{
			}
			AppDebug.Log("合帧未完成:已清理半成品输出文件");
		}
	}

	public const string FrameExt = ".jpg";

	public const int FrameJpegQuality = 95;

	[ThreadStatic]
	private static byte[]? _yPlane;

	[ThreadStatic]
	private static byte[]? _uPlane;

	[ThreadStatic]
	private static byte[]? _vPlane;

	// 颜色换算的临时 int[](一帧 1080p 就是 8MB)。以前每喂一帧都新分配一次,
	// 10 秒 30fps 成片会往 LOH 里扔约 2.4GB;按线程复用到下一帧,帧尾仍由编码器
	// 同步拷进 MediaCodec 的输入缓冲,不存在跨帧持有。
	[ThreadStatic]
	private static int[]? _pixelScratch;

	private const int PixelScratchMax = 4194304;

	private const long ParallelMinPixels = 120000L;

	// 并行一致性自检只依赖当前进程的转换实现、CPU 并行度和 ConvParallel 开关：
	// 通过后记住“哪套 CPU 数已校验”，同一进程后续作业直接复用；任何失败/切换开关都会清掉，
	// 绝不把失败结果当成功缓存，也不写入磁盘（重启进程会重新校验）。
	private static volatile bool _convParallel = Environment.ProcessorCount >= 4;

	private static readonly object _parallelVerifyLock = new object();

	private static int _parallelVerifiedCpus = -1;

	private static int _parallelVerifiedDegrees = -1;

	private static string _parallelVerifiedText = "";

	public static bool ConvParallel
	{
		get
		{
			return _convParallel;
		}
		set
		{
			lock (_parallelVerifyLock)
			{
				if (_convParallel == value)
				{
					return;
				}
				_convParallel = value;
				_parallelVerifiedCpus = -1;
				_parallelVerifiedDegrees = -1;
				_parallelVerifiedText = "";
			}
		}
	}

	public static int ConvDegrees { get; set; }

	internal static int Degrees
	{
		get
		{
			if (ConvDegrees <= 0)
			{
				return Math.Clamp(DeviceCapabilities.RifeThreads, 1, 4);
			}
			return Math.Clamp(ConvDegrees, 1, 8);
		}
	}

	public static string FrameFileName(int index)
	{
		return $"frame_{index:D5}{".jpg"}";
	}

	public static void SaveFrame(SKBitmap bmp, string path)
	{
		using SKImage sKImage = SKImage.FromBitmap(bmp);
		using SKData sKData = sKImage.Encode(SKEncodedImageFormat.Jpeg, 95);
		using FileStream fileStream = File.Create(path);
		sKData.SaveTo(fileStream);
	}

	public static long ProbeDurationMs(string videoPath)
	{
		try
		{
			using MediaMetadataRetriever mediaMetadataRetriever = new MediaMetadataRetriever();
			mediaMetadataRetriever.SetDataSource(videoPath);
			long result;
			return long.TryParse(mediaMetadataRetriever.ExtractMetadata(MetadataKey.Duration), out result) ? result : 0;
		}
		catch
		{
			return 0L;
		}
	}

	public static int ProbeFrameCount(string videoPath, double fpsHint)
	{
		try
		{
			using MediaMetadataRetriever mediaMetadataRetriever = new MediaMetadataRetriever();
			mediaMetadataRetriever.SetDataSource(videoPath);
			if (OperatingSystem.IsAndroidVersionAtLeast(28))
			{
				string text = mediaMetadataRetriever.ExtractMetadata(MetadataKey.VideoFrameCount);
				if (text != null && int.TryParse(text, out var result) && result > 0)
				{
					return result;
				}
			}
			long num = ProbeDurationMs(videoPath);
			if (num <= 0)
			{
				return 0;
			}
			double num2 = ((fpsHint > 0.0) ? fpsHint : 30.0);
			return Math.Max(1, (int)Math.Round((double)num / 1000.0 * num2));
		}
		catch
		{
			return 0;
		}
	}

	public static List<long> ReadSortedPts(string videoPath, int maxSamples = 100000)
	{
		List<long> list = new List<long>();
		try
		{
			using MediaExtractor mediaExtractor = new MediaExtractor();
			mediaExtractor.SetDataSource(videoPath);
			int num = -1;
			for (int i = 0; i < mediaExtractor.TrackCount; i++)
			{
				try
				{
					string @string = mediaExtractor.GetTrackFormat(i).GetString("mime");
					if (@string != null && @string.StartsWith("video/"))
					{
						num = i;
						break;
					}
				}
				catch
				{
				}
			}
			if (num < 0)
			{
				return list;
			}
			mediaExtractor.SelectTrack(num);
			for (int j = 0; j < maxSamples; j++)
			{
				if (!mediaExtractor.Advance())
				{
					break;
				}
				long sampleTime = mediaExtractor.SampleTime;
				if (sampleTime >= 0)
				{
					list.Add(sampleTime);
				}
			}
		}
		catch
		{
		}
		list.Sort();
		for (int num2 = list.Count - 1; num2 > 0; num2--)
		{
			if (list[num2] == list[num2 - 1])
			{
				list.RemoveAt(num2);
			}
		}
		return list;
	}

	public static List<double> SampleFrameDeltasUs(string videoPath, int windows = 8, int perWindow = 40)
	{
		List<double> list = new List<double>();
		try
		{
			long num = ProbeDurationMs(videoPath) * 1000;
			using MediaExtractor mediaExtractor = new MediaExtractor();
			mediaExtractor.SetDataSource(videoPath);
			int num2 = -1;
			for (int i = 0; i < mediaExtractor.TrackCount; i++)
			{
				try
				{
					string @string = mediaExtractor.GetTrackFormat(i).GetString("mime");
					if (@string != null && @string.StartsWith("video/"))
					{
						num2 = i;
						break;
					}
				}
				catch
				{
				}
			}
			if (num2 < 0)
			{
				return list;
			}
			mediaExtractor.SelectTrack(num2);
			for (int j = 0; j < windows; j++)
			{
				if (j > 0)
				{
					if (num <= 0)
					{
						break;
					}
					try
					{
						mediaExtractor.SeekTo(num * j / windows, MediaExtractorSeekTo.ClosestSync);
					}
					catch
					{
						break;
					}
				}
				List<long> list2 = new List<long>(perWindow);
				for (int k = 0; k < perWindow; k++)
				{
					if (!mediaExtractor.Advance())
					{
						break;
					}
					long sampleTime = mediaExtractor.SampleTime;
					if (sampleTime >= 0)
					{
						list2.Add(sampleTime);
					}
				}
				if (list2.Count < 2)
				{
					continue;
				}
				list2.Sort();
				for (int l = 1; l < list2.Count; l++)
				{
					long num3 = list2[l] - list2[l - 1];
					if (num3 > 0)
					{
						list.Add(num3);
					}
				}
			}
		}
		catch
		{
		}
		return list;
	}

	public static double ProbeFpsFromDeltas(string videoPath)
	{
		try
		{
			List<double> list = SampleFrameDeltasUs(videoPath);
			if (list.Count < 8)
			{
				return 0.0;
			}
			list.Sort();
			double num = list[list.Count / 2];
			if (num <= 0.0)
			{
				return 0.0;
			}
			double num2 = 1000000.0 / num;
			return (num2 >= 1.0 && num2 <= 480.0) ? num2 : 0.0;
		}
		catch
		{
			return 0.0;
		}
	}

	public static (int w, int h) ProbeSize(string videoPath)
	{
		try
		{
			using MediaExtractor mediaExtractor = new MediaExtractor();
			mediaExtractor.SetDataSource(videoPath);
			for (int i = 0; i < mediaExtractor.TrackCount; i++)
			{
				MediaFormat trackFormat = mediaExtractor.GetTrackFormat(i);
				string @string = trackFormat.GetString("mime");
				if (@string != null && @string.StartsWith("video/"))
				{
					int item = 0;
					int item2 = 0;
					try
					{
						item = trackFormat.GetInteger("width");
					}
					catch
					{
					}
					try
					{
						item2 = trackFormat.GetInteger("height");
					}
					catch
					{
					}
					return (w: item, h: item2);
				}
			}
		}
		catch
		{
		}
		return (w: 0, h: 0);
	}

	public static int MaxEncodableFps(int w, int h)
	{
		if (w <= 0 || h <= 0)
		{
			return 0;
		}
		MediaCodec mediaCodec = null;
		try
		{
			mediaCodec = MediaCodec.CreateEncoderByType("video/avc");
			MediaCodecInfo.VideoCapabilities videoCapabilities = mediaCodec?.CodecInfo?.GetCapabilitiesForType("video/avc")?.VideoCapabilities;
			if (videoCapabilities == null)
			{
				return 0;
			}
			try
			{
				if (!videoCapabilities.IsSizeSupported(w, h))
				{
					return 0;
				}
			}
			catch
			{
			}
			int[] array = new int[11]
			{
				480, 300, 240, 200, 120, 100, 60, 50, 30, 25,
				24
			};
			foreach (int num in array)
			{
				try
				{
					if (videoCapabilities.AreSizeAndRateSupported(w, h, num))
					{
						return num;
					}
				}
				catch
				{
				}
			}
			return 0;
		}
		catch
		{
			return 0;
		}
		finally
		{
			try
			{
				mediaCodec?.Release();
			}
			catch
			{
			}
		}
	}

	public static async Task<List<long>> ExtractFramesAsync(string videoPath, string frameDir, double? fpsHint, IProgress<(int pct, string msg)>? progress, CancellationToken ct, int pctBase = 0, int pctRange = 30)
	{
		return await Task.Run(delegate
		{
			List<long> list = new List<long>();
			FrameExtractor frameExtractor = FrameExtractor.Open(videoPath, (fpsHint.HasValue && fpsHint.Value > 0.0) ? fpsHint.Value : 30.0);
			try
			{
				while (!frameExtractor.IsEof)
				{
					List<BatchFrame> list2 = frameExtractor.NextBatch(frameDir, 2000, progress, pctBase, pctRange, ct);
					foreach (BatchFrame item in list2)
					{
						list.Add(item.PtsUs);
					}
					if (list2.Count == 0)
					{
						break;
					}
				}
				AppDebug.LogD($"拆帧完成(兼容路径): {list.Count} 帧");
				return list;
			}
			finally
			{
				frameExtractor.Dispose();
			}
		}, ct).ConfigureAwait(continueOnCapturedContext: false);
	}

	internal static void RunRows(int rows, long workPixels, bool parallel, Action<int, int> body)
	{
		int deg = Degrees;
		if (!parallel || deg <= 1 || rows < 8 || workPixels < 120000)
		{
			body(0, rows);
			return;
		}
		try
		{
			Parallel.For(0, deg, delegate(int part)
			{
				int num = (rows + deg - 1) / deg;
				int num2 = part * num;
				int num3 = Math.Min(rows, num2 + num);
				if (num2 < num3)
				{
					body(num2, num3);
				}
			});
		}
		catch
		{
			body(0, rows);
		}
	}

	internal static (ColorMat Mat, string Tags) ProbeColor(string videoPath, bool announce = false, (int Std, int Trc, int Rng) decodedTags = default((int Std, int Trc, int Rng)))
	{
		ReadColorTags(videoPath, out var std, out var trc, out var rng, out var longSide);
		ColorMat? colorMat;
		string item;
		if (std != 0 || trc != 0 || rng != 0)
		{
			colorMat = ColorMat.FromTags(std, trc, rng, longSide);
			item = "沿用源片";
		}
		else
		{
			ColorMat? colorMat2 = ColorMat.FromTags(decodedTags.Std, decodedTags.Trc, decodedTags.Rng, longSide);
			if (colorMat2.HasValue)
			{
				colorMat = colorMat2;
				(int Std, int Trc, int Rng) tuple = decodedTags;
				std = tuple.Std;
				trc = tuple.Trc;
				rng = tuple.Rng;
				item = "取自解码器";
			}
			else
			{
				colorMat = ColorMat.FromTags(0, 0, 0, longSide);
				item = "源未标(按尺寸判)";
			}
		}
		if (!colorMat.HasValue)
		{
			if (announce)
			{
				AppDebug.Log((trc == 6 || trc == 7) ? "源片声明 HDR:本版不做色调映射,按 BT.601/limited 换算成 SDR" : $"源片色彩标签(标准 {std}/传递 {trc})本版不认:按 BT.601/limited 换算成 SDR");
			}
			colorMat = ColorMat.Default;
			item = "源标签本版不采用";
		}
		return (Mat: colorMat.Value, Tags: item);
	}

	private static void ReadColorTags(string videoPath, out int std, out int trc, out int rng, out int longSide)
	{
		std = (trc = (rng = (longSide = 0)));
		MediaExtractor mediaExtractor = null;
		try
		{
			mediaExtractor = new MediaExtractor();
			mediaExtractor.SetDataSource(videoPath);
			for (int i = 0; i < mediaExtractor.TrackCount; i++)
			{
				MediaFormat trackFormat = mediaExtractor.GetTrackFormat(i);
				if (trackFormat != null && trackFormat.GetString("mime")?.StartsWith("video/") == true)
				{
					std = SafeTag(trackFormat, "color-standard");
					trc = SafeTag(trackFormat, "color-transfer");
					rng = SafeTag(trackFormat, "color-range");
					int val = SafeTag(trackFormat, "width");
					int val2 = SafeTag(trackFormat, "height");
					longSide = Math.Max(val, val2);
					break;
				}
			}
		}
		catch (Exception ex)
		{
			AppDebug.LogD("读源片色彩标签失败:" + ex.GetType().Name);
		}
		finally
		{
			try
			{
				mediaExtractor?.Release();
			}
			catch
			{
			}
		}
	}

	private static int SafeTag(MediaFormat f, string key)
	{
		try
		{
			return f.GetInteger(key);
		}
		catch
		{
			return 0;
		}
	}

	private unsafe static void YuvRowsToBgra(byte* yBase, byte* uBase, byte* vBase, byte* dst, int w, int yRow, int yPix, int uRow, int uPix, int vRow, int vPix, int yLen, int uLen, int vLen, ColorMat m, int from, int to)
	{
		int yk = m.Yk;
		int yo = m.Yo;
		int rv = m.Rv;
		int gu = m.Gu;
		int gv = m.Gv;
		int bu = m.Bu;
		for (int i = from; i < to; i++)
		{
			int num = i * yRow;
			int num2 = (i >> 1) * uRow;
			int num3 = (i >> 1) * vRow;
			bool flag = num + (w - 1) * yPix < yLen;
			byte* ptr = yBase + num;
			byte* ptr2 = dst + (long)i * (long)w * 4;
			for (int j = 0; j < w; j += 2)
			{
				int num4 = j >> 1;
				int num5 = num2 + num4 * uPix;
				int num6 = num3 + num4 * vPix;
				int num7 = ((num5 < uLen) ? uBase[num5] : 128) - 128;
				int num8 = ((num6 < vLen) ? vBase[num6] : 128) - 128;
				int num9 = rv * num8 + 128;
				int num10 = -gu * num7 - gv * num8 + 128;
				int num11 = bu * num7 + 128;
				int num12 = yk * ((flag ? ptr[j * yPix] : ((byte)yo)) - yo);
				int num13 = num12 + num9 >> 8;
				int num14 = num12 + num10 >> 8;
				int num15 = num12 + num11 >> 8;
				*ptr2 = (byte)((num15 >= 0) ? ((num15 > 255) ? 255u : ((uint)num15)) : 0u);
				ptr2[1] = (byte)((num14 >= 0) ? ((num14 > 255) ? 255u : ((uint)num14)) : 0u);
				ptr2[2] = (byte)((num13 >= 0) ? ((num13 > 255) ? 255u : ((uint)num13)) : 0u);
				ptr2[3] = byte.MaxValue;
				if (j + 1 >= w)
				{
					break;
				}
				int num16 = yk * ((flag ? ptr[(j + 1) * yPix] : ((byte)yo)) - yo);
				num13 = num16 + num9 >> 8;
				num14 = num16 + num10 >> 8;
				num15 = num16 + num11 >> 8;
				ptr2[4] = (byte)((num15 >= 0) ? ((num15 > 255) ? 255u : ((uint)num15)) : 0u);
				ptr2[5] = (byte)((num14 >= 0) ? ((num14 > 255) ? 255u : ((uint)num14)) : 0u);
				ptr2[6] = (byte)((num13 >= 0) ? ((num13 > 255) ? 255u : ((uint)num13)) : 0u);
				ptr2[7] = byte.MaxValue;
				ptr2 += 8;
			}
		}
	}

	private unsafe static void YuvRowsDispatch(nint yD, nint uD, nint vD, nint dst, int w, int rows, int yRow, int yPix, int uRow, int uPix, int vRow, int vPix, int yLen, int uLen, int vLen, ColorMat m, bool parallel)
	{
		RunRows(rows, (long)w * (long)rows, parallel, delegate(int from, int to)
		{
			YuvRowsToBgra((byte*)yD, (byte*)uD, (byte*)vD, (byte*)dst, w, yRow, yPix, uRow, uPix, vRow, vPix, yLen, uLen, vLen, m, from, to);
		});
	}

	private unsafe static void Yuv420ToBgra(Android.Media.Image image, SKBitmap bmp, int w, int h, ColorMat m)
	{
		Android.Media.Image.Plane[] planes = image.GetPlanes();
		Android.Media.Image.Plane plane = planes[0];
		Android.Media.Image.Plane plane2 = planes[1];
		Android.Media.Image.Plane plane3 = planes[2];
		int rowStride = plane.RowStride;
		int pixelStride = plane.PixelStride;
		int rowStride2 = plane2.RowStride;
		int pixelStride2 = plane2.PixelStride;
		int rowStride3 = plane3.RowStride;
		int pixelStride3 = plane3.PixelStride;
		ByteBuffer buffer = plane.Buffer;
		ByteBuffer buffer2 = plane2.Buffer;
		ByteBuffer buffer3 = plane3.Buffer;
		int num = buffer.Remaining();
		int num2 = buffer2.Remaining();
		int num3 = buffer3.Remaining();
		byte[] array = _yPlane;
		if (array == null || array.Length < num)
		{
			array = (_yPlane = new byte[num]);
		}
		buffer.Get(array, 0, num);
		byte[] array2 = _uPlane;
		if (array2 == null || array2.Length < num2)
		{
			array2 = (_uPlane = new byte[num2]);
		}
		buffer2.Get(array2, 0, num2);
		byte[] array3 = _vPlane;
		if (array3 == null || array3.Length < num3)
		{
			array3 = (_vPlane = new byte[num3]);
		}
		buffer3.Get(array3, 0, num3);
		fixed (byte* yD = array)
		{
			fixed (byte* uD = array2)
			{
				fixed (byte* vD = array3)
				{
					nint pixels = bmp.GetPixels();
					YuvRowsDispatch((nint)yD, (nint)uD, (nint)vD, pixels, w, h, rowStride, pixelStride, rowStride2, pixelStride2, rowStride3, pixelStride3, num, num2, num3, m, ConvParallel);
				}
			}
		}
	}

	public static int ReadRotationDegrees(string videoPath)
	{
		try
		{
			using MediaMetadataRetriever mediaMetadataRetriever = new MediaMetadataRetriever();
			mediaMetadataRetriever.SetDataSource(videoPath);
			int result;
			return int.TryParse(mediaMetadataRetriever.ExtractMetadata(MetadataKey.VideoRotation), out result) ? ((result % 360 + 360) % 360) : 0;
		}
		catch
		{
			return 0;
		}
	}

	private static int WriteAudioSamples(MediaMuxer muxer, int audioTrackIndex, MediaExtractor ex, int srcTrack, long maxPtsUs, CancellationToken ct)
	{
		int num = 0;
		int num2 = 0;
		int value = -1;
		long num3 = -1L;
		long num4 = -1L;
		long num5 = -1L;
		MediaCodec.BufferInfo bufferInfo = new MediaCodec.BufferInfo();
		using ByteBuffer byteBuffer = ByteBuffer.AllocateDirect(262144);
		ex.SelectTrack(srcTrack);
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			if (!ex.Advance())
			{
				break;
			}
			long num6 = ex.SampleTime;
			if (num6 < 0)
			{
				break;
			}
			if (num6 > maxPtsUs)
			{
				if (num3 < 0)
				{
					num3 = num6 - maxPtsUs;
				}
				break;
			}
			int num7 = ex.ReadSampleData(byteBuffer, 0);
			if (num7 < 0)
			{
				break;
			}
			if (num == 0)
			{
				value = num7;
			}
			if (num5 >= 0 && num6 <= num5)
			{
				num6 = num5 + 1;
				num2++;
			}
			bufferInfo.Set(0, num7, num6, MediaCodecBufferFlags.None);
			muxer.WriteSampleData(audioTrackIndex, byteBuffer, bufferInfo);
			if (num4 < 0)
			{
				num4 = num6;
			}
			num5 = num6;
			num++;
		}
		if (num > 0)
		{
			if (maxPtsUs - num5 > 80000)
			{
				AppDebug.Log($"⚠ 音频比画面短 {(maxPtsUs - num5) / 1000} ms,成片末尾会是静音");
			}
			if (num3 > 80000)
			{
				AppDebug.Log($"⚠ 音频比画面长 {num3 / 1000} ms,已截到画面长度(结尾会掐一下)");
			}
			AppDebug.LogD($"音频直通明细: {num} 个样本,首样本 {value} 字节,{(double)num4 / 1000.0:0.#}ms → {(double)num5 / 1000.0:0.#}ms" + ((num2 > 0) ? $"(夹齐时间戳 {num2} 个)" : ""));
		}
		else
		{
			AppDebug.Log($"⚠ 音频直通:未读取到任何样本(源轨 {srcTrack})→ 成片将不含音频");
		}
		return num;
	}

	private static Bitmap? DecodeToSize(string path, int w, int h)
	{
		BitmapFactory.Options options = new BitmapFactory.Options
		{
			InJustDecodeBounds = true
		};
		BitmapFactory.DecodeFile(path, options);
		if (options.OutWidth <= 0 || options.OutHeight <= 0)
		{
			return null;
		}
		int num = 1;
		while (options.OutWidth / (num * 2) >= w && options.OutHeight / (num * 2) >= h)
		{
			num *= 2;
		}
		BitmapFactory.Options options2 = new BitmapFactory.Options
		{
			InSampleSize = num,
			InPreferredConfig = Bitmap.Config.Argb8888
		};
		Bitmap bitmap = BitmapFactory.DecodeFile(path, options2);
		if (bitmap == null)
		{
			return null;
		}
		if (bitmap.Width == w && bitmap.Height == h)
		{
			return bitmap;
		}
		Bitmap bitmap2 = Bitmap.CreateScaledBitmap(bitmap, w, h, true);
		if (bitmap2 == null)
		{
			bitmap.Recycle();
			AppDebug.Log($"⚠ CreateScaledBitmap 失败({bitmap.Width}×{bitmap.Height}→{w}×{h}),跳过该帧");
			return null;
		}
		if (bitmap2 != bitmap)
		{
			bitmap.Recycle();
		}
		return bitmap2;
	}

	private static int PickColorFormat(MediaCodec encoder, out bool semiPlanar)
	{
		semiPlanar = true;
		try
		{
			IList<int> list = (encoder.CodecInfo?.GetCapabilitiesForType("video/avc"))?.ColorFormats;
			if (list != null && list.Count > 0)
			{
				foreach (int item in list)
				{
					if (item == 21)
					{
						return 21;
					}
				}
				foreach (int item2 in list)
				{
					if (item2 == 19)
					{
						semiPlanar = false;
						return 19;
					}
				}
				AppDebug.Log("⚠ 编码器上报的颜色格式里没有 NV12(21)/I420(19)(支持列表 [" + string.Join(",", list) + "]),改由候选链逐一试(含软件编码器)");
			}
		}
		catch (Exception ex)
		{
			AppDebug.Log("查询编码器颜色格式失败,按 NV12(21) 尝试: " + ex.Message);
		}
		return 21;
	}

	private static string? FindSoftwareAvcEncoder()
	{
		try
		{
			foreach (MediaCodecInfo item in AllCodecInfos())
			{
				if (item == null || !item.IsEncoder)
				{
					continue;
				}
				string text = item.Name ?? "";
				if (!text.Contains("google", StringComparison.OrdinalIgnoreCase) && !text.StartsWith("c2.android", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				string[] supportedTypes = item.GetSupportedTypes();
				if (supportedTypes == null)
				{
					continue;
				}
				string[] array = supportedTypes;
				for (int i = 0; i < array.Length; i++)
				{
					if (string.Equals(array[i], "video/avc", StringComparison.OrdinalIgnoreCase))
					{
						return text;
					}
				}
			}
		}
		catch (Exception ex)
		{
			AppDebug.Log("查找软件编码器失败: " + ex.Message);
		}
		return null;
	}

	private static IEnumerable<MediaCodecInfo?> AllCodecInfos()
	{
		int codecCount = MediaCodecList.CodecCount;
		MediaCodecInfo[] array = new MediaCodecInfo[codecCount];
		for (int i = 0; i < codecCount; i++)
		{
			array[i] = MediaCodecList.GetCodecInfoAt(i);
		}
		return array;
	}

	private static bool SafeBitrateModeSupported(MediaCodecInfo.EncoderCapabilities ec, BitrateMode mode)
	{
		try
		{
			return ec.IsBitrateModeSupported(mode);
		}
		catch (Exception ex)
		{
			AppDebug.Log($"⚠ 查询码控模式 {mode} 支持情况失败(按不支持处理): {ex.GetType().Name}");
			return false;
		}
	}

	public static int TargetBitrate(int w, int h, int fps, bool high)
	{
		return TargetBitrate((long)w * (long)h, fps, high);
	}

	public static int TargetBitrate(long px, int fps, bool high)
	{
		double num = (high ? 0.14 : 0.07);
		return (int)Math.Clamp((double)px * (double)Math.Max(1, fps) * num, 2000000.0, 60000000.0);
	}

	internal static byte[] SkiaToPlanar420(SKBitmap bmp)
	{
		return SkiaToYuv420(bmp, semiPlanar: false, ColorMat.Default);
	}

	internal static byte[] SkiaToPlanar420(SKBitmap bmp, byte[]? reuse)
	{
		return SkiaToYuv420(bmp, semiPlanar: false, ColorMat.Default, reuse);
	}

	/// <summary>颜色往返自检:已知色 → YUV420 → 回到 BGRA,验证两条转换口径是否一致。
	/// 只在启动时跑一次,用于定性"编码输出 R/B 互换"到底发生在写还是读。</summary>
	internal static string ColorRoundTripCheck()
	{
		try
		{
			using SKBitmap src = new SKBitmap(new SKImageInfo(8, 8, SKColorType.Bgra8888, SKAlphaType.Opaque));
			using (SKCanvas canvas = new SKCanvas(src))
			{
				canvas.Clear(new SKColor(200, 30, 40));
			}
			byte[] yuv = SkiaToYuv420(src, semiPlanar: false, ColorMat.Default);
			using SKBitmap back = new SKBitmap(new SKImageInfo(8, 8, SKColorType.Bgra8888, SKAlphaType.Opaque));
			PlanarToBgra(yuv, 0, back, 8, 8);
			SKColor got = back.GetPixel(4, 4);
			int ub = yuv[64], vb = yuv[80];
			return $"颜色往返自检: 输入 rgb(200,30,40) → I420(U={ub} V={vb}) → 回来 rgb({got.Red},{got.Green},{got.Blue})"
				+ (Math.Abs(got.Red - 200) <= 6 && Math.Abs(got.Blue - 40) <= 6 ? " · 一致" : " · 不一致(R/B 或 U/V 口径不同)");
		}
		catch (Exception ex)
		{
			return "颜色往返自检失败: " + ex.GetType().Name + " " + ex.Message;
		}
	}
	internal unsafe static void PlanarToBgra(byte[] yuv, int off, SKBitmap bmp, int w, int h)
	{
		int num = w * h;
		int num2 = num / 4;
		if (off < 0 || off + num + num2 * 2 > yuv.Length)
		{
			throw new ArgumentOutOfRangeException("off", $"YUV420 缓冲不够:偏移 {off} + 帧 {num + num2 * 2} > {yuv.Length}");
		}
		fixed (byte* ptr = yuv)
		{
			byte* ptr2 = ptr + off;
			YuvRowsDispatch((nint)ptr2, (nint)(ptr2 + num), (nint)(ptr2 + num + num2), bmp.GetPixels(), w, h, w, 1, w / 2, 1, w / 2, 1, num, num2, num2, ColorMat.Default, ConvParallel);
		}
	}

	private static byte[] BitmapToI420(Bitmap bmp, int w, int h, ColorMat m)
	{
		return BitmapToYuv420(bmp, w, h, semiPlanar: false, m);
	}

	private static byte[] BitmapToNv12(Bitmap bmp, int w, int h, ColorMat m)
	{
		return BitmapToYuv420(bmp, w, h, semiPlanar: true, m);
	}

	private static byte[] BitmapToYuv420(Bitmap bmp, int w, int h, bool semiPlanar, ColorMat m)
	{
		int num = w * h;
		byte[] array = new byte[num * 3 / 2];
		int[] array2 = RentPixelScratch(num);
		bmp.GetPixels(array2, 0, w, 0, 0, w, h);
		Yuv420FromPixels(array2, array, w, h, semiPlanar, m, ConvParallel);
		return array;
	}

	private static byte[] SkiaToYuv420(SKBitmap bmp, bool semiPlanar, ColorMat m, byte[]? reuse = null)
	{
		int width = bmp.Width;
		int height = bmp.Height;
		int num = width * height;
		int num3 = num * 3 / 2;
		byte[] array = ((reuse != null && reuse.Length == num3) ? reuse : new byte[num3]);
		int[] array2 = RentPixelScratch(num);
		int rowBytes = bmp.RowBytes;
		if (rowBytes == width * 4)
		{
			Marshal.Copy(bmp.GetPixels(), array2, 0, num);
		}
		else
		{
			nint pixels = bmp.GetPixels();
			for (int i = 0; i < height; i++)
			{
				Marshal.Copy(pixels + i * rowBytes, array2, i * width, width);
			}
		}
		// ⚠ SkiaSharp 在安卓上解出来的位图常是 Rgba8888(不是 Bgra8888)。Yuv420FromPixels 按
		//   小端 int 的 0xAARRGGBB 取通道(对 BGRA 内存正确),遇到 RGBA 内存就会把 R/B 换过来
		//   —— 成片里红变蓝、蓝变红,而静态 PNG 不受影响(不走 YUV)。这里按实际颜色类型对齐。
		if (bmp.ColorType == SKColorType.Rgba8888)
		{
			for (int k = 0; k < num; k++)
			{
				int v = array2[k];
				array2[k] = (int)((uint)(v & 0xFF00FF00) | ((uint)(v & 0xFF) << 16) | ((uint)(v >> 16) & 0xFFu));
			}
		}
		Yuv420FromPixels(array2, array, width, height, semiPlanar, m, ConvParallel);
		return array;
	}

	internal static void ReleasePixelScratch()
	{
		_pixelScratch = null;
	}

	private static int[] RentPixelScratch(int length)
	{
		if (length <= 0)
		{
			return System.Array.Empty<int>();
		}
		int[] array = _pixelScratch;
		if (array != null && array.Length >= length)
		{
			PerfCounters.PixelScratchReuse();
			return array;
		}
		if (length > PixelScratchMax)
		{
			return new int[length];
		}
		return (_pixelScratch = new int[length]);
	}

	private static void Yuv420FromPixels(int[] pixels, byte[] yuv, int w, int h, bool semiPlanar, ColorMat m, bool parallel)
	{
		int frameSize = w * h;
		int yr = m.Yr;
		int yg = m.Yg;
		int yb = m.Yb;
		int yo = m.Yo2;
		int ur = m.Ur;
		int ug = m.Ug;
		int ub = m.Ub;
		int vr = m.Vr;
		int vg = m.Vg;
		int vb = m.Vb;
		RunRows(h, (long)w * (long)h, parallel, delegate(int from, int to)
		{
			for (int i = from; i < to; i++)
			{
				int num = i * w;
				for (int j = 0; j < w; j++)
				{
					int num2 = pixels[num + j];
					int num3 = (num2 >> 16) & 0xFF;
					int num4 = (num2 >> 8) & 0xFF;
					int num5 = num2 & 0xFF;
					yuv[num + j] = (byte)Math.Clamp((yr * num3 + yg * num4 + yb * num5 + 128 >> 8) + yo, 0, 255);
				}
			}
		});
		int pairs = (w + 1) / 2;
		int num6 = (h + 1) / 2;
		int vPlaneBase = frameSize + frameSize / 4;
		RunRows(num6, (long)w * (long)num6, parallel, delegate(int from, int to)
		{
			for (int k = from; k < to; k++)
			{
				int num7 = k * 2;
				int num8 = k * pairs;
				int num9 = frameSize + (semiPlanar ? (num8 * 2) : num8);
				int num10 = vPlaneBase + num8;
				int num11 = Math.Min(num7 + 1, h - 1) * w;
				for (int l = 0; l < pairs; l++)
				{
					int num12 = l * 2;
					int num13 = pixels[num11 + Math.Min(num12 + 1, w - 1)];
					int num14 = (num13 >> 16) & 0xFF;
					int num15 = (num13 >> 8) & 0xFF;
					int num16 = num13 & 0xFF;
					int num17 = ur * num14 + ug * num15 + ub * num16 + 128 >> 8;
					int num18 = vr * num14 + vg * num15 + vb * num16 + 128 >> 8;
					if (semiPlanar)
					{
						yuv[num9 + l * 2] = (byte)Math.Clamp(num17 + 128, 0, 255);
						yuv[num9 + l * 2 + 1] = (byte)Math.Clamp(num18 + 128, 0, 255);
					}
					else
					{
						yuv[num9 + l] = (byte)Math.Clamp(num17 + 128, 0, 255);
						yuv[num10 + l] = (byte)Math.Clamp(num18 + 128, 0, 255);
					}
				}
			}
		});
	}

	public unsafe static (string Text, bool Passed) VerifyParallelConversions()
	{
		try
		{
			int cpus = Environment.ProcessorCount;
			int degrees = Degrees;
			lock (_parallelVerifyLock)
			{
				if (!_convParallel)
				{
					return (Text: "并行一致性自检: 未启用转换并行(串行),无需校验", Passed: true);
				}
				if (_parallelVerifiedCpus == cpus && _parallelVerifiedDegrees == degrees && _parallelVerifiedText.Length > 0)
				{
					return (Text: _parallelVerifiedText + "（本进程已校验通过，后续作业直接复用）", Passed: true);
				}
				int num = 1920;
				int num2 = 1080;
				Random random = new Random(20260914);
				int num3 = num * num2;
				int num4 = num / 2 * (num2 / 2);
				byte[] array = new byte[num3];
				byte[] array2 = new byte[num4];
				byte[] array3 = new byte[num4];
				random.NextBytes(array);
				random.NextBytes(array2);
				random.NextBytes(array3);
				byte[] array4 = new byte[num * num2 * 4];
				byte[] array5 = new byte[num * num2 * 4];
				fixed (byte* yD = array)
				{
					fixed (byte* uD = array2)
					{
						fixed (byte* vD = array3)
						{
							fixed (byte* dst = array4)
							{
								fixed (byte* dst2 = array5)
								{
									YuvRowsDispatch((nint)yD, (nint)uD, (nint)vD, (nint)dst, num, num2, num, 1, num / 2, 1, num / 2, 1, num3, num4, num4, ColorMat.Default, parallel: false);
									YuvRowsDispatch((nint)yD, (nint)uD, (nint)vD, (nint)dst2, num, num2, num, 1, num / 2, 1, num / 2, 1, num3, num4, num4, ColorMat.Default, parallel: true);
								}
							}
						}
					}
				}
				long num5 = MaxDiff(array4, array5);
				int[] array6 = new int[num * num2];
				for (int i = 0; i < array6.Length; i++)
				{
					array6[i] = -16777216 | (random.Next(256) << 16) | (random.Next(256) << 8) | random.Next(256);
				}
				byte[] array7 = new byte[num * num2 * 3 / 2];
				Yuv420FromPixels(array6, array7, num, num2, semiPlanar: true, ColorMat.Default, parallel: false);
				byte[] array8 = new byte[num * num2 * 3 / 2];
				Yuv420FromPixels(array6, array8, num, num2, semiPlanar: true, ColorMat.Default, parallel: true);
				byte[] array9 = new byte[num * num2 * 3 / 2];
				Yuv420FromPixels(array6, array9, num, num2, semiPlanar: false, ColorMat.Default, parallel: false);
				byte[] array10 = new byte[num * num2 * 3 / 2];
				Yuv420FromPixels(array6, array10, num, num2, semiPlanar: false, ColorMat.Default, parallel: true);
				long num6 = MaxDiff(array7, array8);
				long num7 = MaxDiff(array9, array10);
				long num8 = Math.Max(num5, Math.Max(num6, num7));
				string text = $"并行一致性自检(合成 {num}×{num2},{Degrees} 路): YUV→BGRA 最大差 {num5} · RGB→NV12 最大差 {num6} · RGB→I420 最大差 {num7}";
				if (num8 == 0L)
				{
					_parallelVerifiedCpus = cpus;
					_parallelVerifiedDegrees = degrees;
					_parallelVerifiedText = text + " → 逐字节一致,并行未改变任何输出";
					return (Text: _parallelVerifiedText, Passed: true);
				}
				_convParallel = false;
				_parallelVerifiedCpus = -1;
				_parallelVerifiedDegrees = -1;
				_parallelVerifiedText = "";
				return (Text: text + " → ⚠ 发现不一致,已自动退回串行实现(请把这一行反馈给开发者)", Passed: false);
			}
		}
		catch (Exception ex)
		{
			lock (_parallelVerifyLock)
			{
				_convParallel = false;
				_parallelVerifiedCpus = -1;
				_parallelVerifiedDegrees = -1;
				_parallelVerifiedText = "";
			}
			return (Text: $"并行一致性自检失败({ex.GetType().Name}: {ex.Message.Split('\n')[0]})→ 已自动退回串行实现", Passed: false);
		}
	}

	private static long MaxDiff(byte[] a, byte[] b)
	{
		if (a.Length != b.Length)
		{
			return 255L;
		}
		byte b2 = 0;
		for (int i = 0; i < a.Length; i++)
		{
			byte b3 = (byte)Math.Abs(a[i] - b[i]);
			if (b3 > b2)
			{
				b2 = b3;
			}
		}
		return b2;
	}
}
