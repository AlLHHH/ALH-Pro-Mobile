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
	public readonly record struct BatchFrame(int Index, long PtsUs, string Path, SKBitmap? Bmp = null)
	{
		internal byte[]? Planes { get; init; }
		internal int Width { get; init; }
		internal int Height { get; init; }
	}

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

		private ColorMat _mat;

		private bool _decColorProbed;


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
		internal Func<int, byte[]>? RentPlanar;
		internal Func<int,int,SKBitmap>? RentBitmap;
		internal ColorMat Matrix => _mat;
		internal long TrackDurationUs { get; private set; }
		private int[]? _retrieverRow;
		private int _planarFrames;

		public int ProducedFrames => _produced;

		public int TotalFrames { get; private set; }

		private void ProbeDecoderColor()
		{
			if (_decColorProbed)
			{
				return;
			}
			_decColorProbed = true;
			using MediaFormat mediaFormat = _codec?.OutputFormat;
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

		public static FrameExtractor Open(string videoPath, double fpsHint, int? total = null)
		{
			FrameExtractor frameExtractor = new FrameExtractor(videoPath, fpsHint);
			frameExtractor.TotalFrames = total ?? ProbeFrameCount(videoPath, fpsHint);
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
			if (!MemoryMode) Directory.CreateDirectory(frameDir);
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
				ReleaseExtractor(_ex);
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
			_linearScratch = null;
			_codec = null;
			_ex = null;
			_retriever = null;
		}

		private void OpenCodec()
		{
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
			try { TrackDurationUs = mediaFormat.GetLong("durationUs"); } catch { }
			_mat = ProbeColor(_videoPath).Mat;
			string text = mediaFormat.GetString("mime") ?? throw new InvalidOperationException("视频轨没有 mime");
			_codec = MediaCodec.CreateDecoderByType(text) ?? throw new InvalidOperationException("这台设备没有 " + text + " 解码器");
			_codec.Configure(mediaFormat, null, null, MediaCodecConfigFlags.None);
			_codec.Start();
			SequentialMode = true;
		}

		private bool _linearOutput;
		private byte[]? _linearScratch;

		private Android.Media.Image? ReadImage(int index)
		{
			if (_linearOutput) return null;
			try { return _codec.GetOutputImage(index); }
			catch (Exception ex) when (ex is Java.Lang.UnsupportedOperationException or Java.Lang.IllegalStateException
				or Java.Lang.IllegalArgumentException or NotSupportedException)
			{
				if (_colorFormat is not (PlaneLayout.I420 or PlaneLayout.Nv12)) throw;
				AppDebug.LogD($"[解码] Image 接口不可用，尝试线性缓冲（{ex.GetType().Name}）");
				return null;
			}
		}

		private unsafe BatchFrame ReadLinearFrame(int index, long pts, string frameDir)
		{
			if (_colorFormat is not (PlaneLayout.I420 or PlaneLayout.Nv12))
				throw new InvalidOperationException($"解码器无法提供可读画面（{PlaneLayout.Describe(_colorFormat)}）");
			using var format = _codec.OutputFormat;
			int codedW = SafeTag(format, "width"), codedH = SafeTag(format, "height");
			int stride = SafeTag(format, "stride"), slice = SafeTag(format, "slice-height");
			int left = SafeTag(format, "crop-left"), top = SafeTag(format, "crop-top");
			int w = format.ContainsKey("crop-right") ? checked(SafeTag(format, "crop-right") - left + 1) : codedW;
			int h = format.ContainsKey("crop-bottom") ? checked(SafeTag(format, "crop-bottom") - top + 1) : codedH;
			if (stride == 0) stride = codedW;
			if (slice == 0) slice = codedH;
			using var bytes = _codec.GetOutputBuffer(index);
			if (bytes == null || !bytes.IsDirect || _info.Offset < 0 || _info.Size <= 0 ||
				(long)_info.Offset + _info.Size > bytes.Capacity() || w <= 0 || h <= 0 ||
				(long)w*h > _info.Size || left < 0 || top < 0 || (long)w + left > codedW || (long)h + top > codedH)
				throw new InvalidOperationException($"解码器返回无效缓冲（{PlaneLayout.Describe(_colorFormat)}）");
			var address = bytes.GetDirectBufferAddress();
			if (address == IntPtr.Zero) throw new InvalidOperationException("无法读取解码器缓冲");
			int length = checked(w*h*3/2);
			bool planar = MemoryMode && RentPlanar != null;
			if (!planar && _linearScratch?.Length != length) _linearScratch = new byte[length];
			byte[] raw = planar ? RentPlanar!(length) : _linearScratch!;
			PlaneLayout.FromDecoder(new ReadOnlySpan<byte>((byte*)address + _info.Offset, _info.Size),
				_colorFormat, stride, slice, left, top, w, h, raw);
			GC.KeepAlive(bytes);
			if (!_linearOutput)
				AppDebug.LogD($"[解码] 使用 {PlaneLayout.Describe(_colorFormat)} 线性缓冲，{w}×{h}，行跨度 {stride}，存储高度 {slice}");
			_linearOutput = true;
			if (planar)
			{
				_planarFrames++;
				return new BatchFrame(_produced, pts, "") { Planes = raw, Width = w, Height = h };
			}
			var bitmap = RentBitmap?.Invoke(w, h) ?? new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
			try
			{
				PlanarToBgra(raw, 0, bitmap, w, h, _mat);
				if (MemoryMode) return new BatchFrame(_produced, pts, "", bitmap) { Width = w, Height = h };
				string path = System.IO.Path.Combine(frameDir, FrameFileName(_produced));
				SaveFrame(bitmap, path);
				return new BatchFrame(_produced, pts, path) { Width = w, Height = h };
			}
			catch { if (MemoryMode) bitmap.Dispose(); throw; }
			finally { if (!MemoryMode) bitmap.Dispose(); }
		}

		private void PumpCodec(string frameDir, int maxFrames, IProgress<(int pct, string msg)>? progress, int pctBase, int pctRange, CancellationToken ct, List<BatchFrame> list)
		{
			static long Active() => Environment.TickCount64 - JobPause.TotalPausedMs;
			var deadline = new CodecDeadline(Active(), _produced == 0, _inputDone);
			long inputPts = -1, outputPts = -1;
			int status = -1;
			while (!_outputDone && list.Count < maxFrames)
			{
				ct.ThrowIfCancellationRequested();
				JobPause.Wait(ct);
				if (deadline.Expired(Active()))
				{
					string reason = $"解码无新画面 codec={_codec.Name} 帧={_produced} 输入PTS={inputPts} 输出PTS={outputPts} 状态={status} EOS={_inputDone}";
					AppDebug.Log(reason);
					throw new TimeoutException(reason);
				}
				if (!_inputDone)
				{
					int num = _codec.DequeueInputBuffer(MemoryMode ? 1000L : 10000L);
					if (num >= 0)
					{
						using ByteBuffer inputBuffer = _codec.GetInputBuffer(num);
						int num2 = _ex.ReadSampleData(inputBuffer, 0);
						if (num2 < 0)
						{
							_codec.QueueInputBuffer(num, 0, 0, 0L, MediaCodecBufferFlags.EndOfStream);
							_inputDone = true;
							deadline.EndInput(Active());
						}
						else
						{
							_codec.QueueInputBuffer(num, 0, num2, inputPts = _ex.SampleTime, MediaCodecBufferFlags.None);
							_ex.Advance();
						}
					}
				}
				long timestamp = Stopwatch.GetTimestamp();
				long num3 = timestamp;
				int num4 = status = _codec.DequeueOutputBuffer(_info, MemoryMode && !_inputDone ? 1000L : 10000L);
				long num5 = Stopwatch.GetTimestamp() - timestamp;
				_ticksDecode += num5;
				long num6 = 0L;
				long num7 = 0L;
				if (num4 == -2)
				{
					try
					{
						_linearOutput = _decColorProbed = false;
						using var outputFormat = _codec.OutputFormat;
						_colorFormat = SafeTag(outputFormat, "color-format");
					}
					catch
					{
					}
					ProbeDecoderColor();
				}
				else if (num4 != -3 && num4 >= 0)
				{
					bool flag = (_info.Flags & MediaCodecBufferFlags.EndOfStream) != 0;
					long presentationTimeUs = outputPts = _info.PresentationTimeUs;
					try
					{
						if (_info.Size > 0)
						{
							using Android.Media.Image image = ReadImage(num4);
							if (image == null)
							{
								ProbeDecoderColor();
								timestamp = Stopwatch.GetTimestamp();
								var frame = ReadLinearFrame(num4, presentationTimeUs, frameDir);
								num6 = Stopwatch.GetTimestamp() - timestamp;
								_ticksConv += num6;
								list.Add(frame);
								_width = frame.Width;
								_height = frame.Height;
								_produced++;
								deadline.Output(Active());
							}
							else
							{
								int width = image.Width;
								int height = image.Height;
								if (width > 0 && height > 0)
								{
									ProbeDecoderColor();
									if (MemoryMode && RentPlanar != null && ((width | height) & 1) == 0)
									{
										timestamp = Stopwatch.GetTimestamp();
										var raw = RentPlanar(checked(width * height * 3 / 2));
										PackImage(image, width, height, raw);
										_ticksConv += Stopwatch.GetTimestamp() - timestamp;
										list.Add(new BatchFrame(_produced, presentationTimeUs, "") { Planes = raw, Width = width, Height = height });
										_planarFrames++;
									}
									else
									{
										SKBitmap sKBitmap = RentBitmap?.Invoke(width, height) ?? new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
										timestamp = Stopwatch.GetTimestamp();
										try { Yuv420ToBgra(image, sKBitmap, width, height, _mat); }
										catch { sKBitmap.Dispose(); throw; }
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
									}
									_produced++;
									deadline.Output(Active());
									_width = width;
									_height = height;
								}
							}
						}
					}
					finally { _codec.ReleaseOutputBuffer(num4, false); }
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
					if (MemoryMode) throw new InvalidOperationException($"第 {num} 帧抓取失败");
					continue;
				}
				using (bitmap)
				{
					if (MemoryMode)
					{
						// GetPixels returns ARGB ints, BGRA bytes on Android's little-endian ABIs.
						int w = bitmap.Width, h = bitmap.Height;
						var frame = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
						try
						{
							const int rows = 32;
							var block = _retrieverRow ??= new int[checked(w * rows)];
							if (block.Length < checked(w * rows)) block = _retrieverRow = new int[w * rows];
							for (int y = 0; y < h; y += rows)
							{
								int n = Math.Min(rows, h - y);
								bitmap.GetPixels(block, 0, w, 0, y, w, n);
								System.Runtime.InteropServices.Marshal.Copy(block, 0,
									frame.GetPixels() + y * frame.RowBytes, w * n);
							}
							list.Add(new BatchFrame(_produced++, num2, "", frame));
						}
						catch { frame.Dispose(); throw; }
						continue;
					}
					using MemoryStream memoryStream = new MemoryStream();
					bitmap.Compress(Bitmap.CompressFormat.Png, 100, memoryStream);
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
				AppDebug.LogD($"顺序解码完成: {_produced} 帧,{_width}×{_height}(colorFormat={_colorFormat}) | 解码 {num / 1000.0:0.##}s / {(_planarFrames > 0 ? $"直接打包 I420 {_planarFrames} 帧，RGB 转换 {_produced - _planarFrames} 帧" : "YUV→RGB")} {num2 / 1000.0:0.##}s / {(MemoryMode ? "内存取帧，零 JPEG" : $"帧编码.png {num3 / 1000.0:0.##}s")} / 其它 {num4 / 1000.0:0.##}s");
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
		private SoftwareHevc? _software;

		private MediaMuxer? _muxer;

		private MediaExtractor? _audioEx;

		private int _audioSrcTrack = -1;
		private bool _convertAudio;
		private long _audioOriginUs;

		private int _audioTrackIndex = -1;

		private bool _muxerStarted;

		private bool _semiPlanar, _imageInput;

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
		internal bool PreserveFrameCount { get; set; }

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

		public static FrameEncodeSession Open(string? firstFrame, string output, double fps, bool highQuality, string? audioSource, int rotationDegrees, CancellationToken ct, double fpsTimeline = 0.0, (int Std, int Trc, int Rng) decodedTags = default((int Std, int Trc, int Rng)), SKBitmap? firstBitmap = null, byte[]? firstPlanes = null, int width = 0, int height = 0)
		{
			return Open(firstFrame, output, fps, VideoExportQuality.FromLegacy(highQuality), audioSource, rotationDegrees, ct, fpsTimeline, decodedTags, firstBitmap, firstPlanes, width, height);
		}

		public static FrameEncodeSession Open(string? firstFrame, string output, double fps, int exportQuality, string? audioSource, int rotationDegrees, CancellationToken ct, double fpsTimeline = 0.0, (int Std, int Trc, int Rng) decodedTags = default((int Std, int Trc, int Rng)), SKBitmap? firstBitmap = null, byte[]? firstPlanes = null, int width = 0, int height = 0,
			bool upscale = false, bool preferSoftware = false, int bitrateFloor = 0, bool keepAudio = true)
		{
			FrameEncodeSession frameEncodeSession = new FrameEncodeSession(output, fps, fpsTimeline);
			try
			{
				frameEncodeSession.OpenCore(firstFrame, exportQuality, audioSource, rotationDegrees, ct, decodedTags, firstBitmap, firstPlanes, width, height, upscale, preferSoftware, bitrateFloor, keepAudio);
				return frameEncodeSession;
			}
			catch
			{
				frameEncodeSession.Dispose();
				throw;
			}
		}

		private void OpenCore(string? firstFrame, int exportQuality, string? audioSource, int rotationDegrees, CancellationToken ct, (int Std, int Trc, int Rng) decodedTags, SKBitmap? firstBitmap, byte[]? firstPlanes, int width, int height,
			bool upscale, bool preferSoftware, int bitrateFloor, bool keepAudio)
		{
			ct.ThrowIfCancellationRequested();
			int quality = VideoExportQuality.Clamp(exportQuality);
			using Bitmap bitmap = firstBitmap == null && firstPlanes == null ? BitmapFactory.DecodeFile(firstFrame) : null;
			if (bitmap == null && firstBitmap == null && firstPlanes == null) throw new InvalidOperationException("首帧解码失败");
			_w = (firstPlanes != null ? width : firstBitmap?.Width ?? bitmap.Width) & ~1;
			_h = (firstPlanes != null ? height : firstBitmap?.Height ?? bitmap.Height) & ~1;
			if (!string.IsNullOrEmpty(audioSource))
			{
				(ColorMat Mat, string Tags) tuple = ProbeColor(audioSource, announce: true, decodedTags);
				ColorMat item = tuple.Mat;
				string item2 = tuple.Tags;
				_mat = item;
				_colorOrigin = item2;
			}
			// Both encoders need the original colour metadata, even for silent exports.
			if (!keepAudio)
			{
				audioSource = null;
				AudioNote = "已关闭保留音频";
			}
			// 首帧源只解码/缩放一次;读不出源帧直接抛出,不能当编码器候选失败吞掉重试。
			using Bitmap firstDecoded = firstBitmap == null && firstPlanes == null ? DecodeToSize(firstFrame, _w, _h) : null;
			if (firstBitmap == null && firstPlanes == null && firstDecoded == null)
			{
				throw new InvalidOperationException("首帧解码失败");
			}
			using SKBitmap firstScaled = firstBitmap != null && (firstBitmap.Width != _w || firstBitmap.Height != _h) ? ScaleTo(firstBitmap, _w, _h) : null;
			var attempts = BuildEncodeAttempts();
			_colorFormat = attempts[0].ColorFormat;
			_semiPlanar = _colorFormat == PlaneLayout.Nv12;
			bool skipFirst = false;
			double formatWaitSeconds = 0.0;
			string lastFailure = null;
			Exception lastException = null;
			string lastEncoderName = "?";
			string lastColorFormats = "?";
			_muxer = new MediaMuxer(_output, MuxerOutputType.Mpeg4);
			for (int i = 0; !preferSoftware && i < attempts.Count; i++)
			{
				ct.ThrowIfCancellationRequested();
				string? wantEnc = attempts[i].Encoder;
				_fps = attempts[i].Rate;
				string mime = attempts[i].Mime;
				if (_fps != (int)Math.Round(_timebase.TimelineFps))
					AppDebug.LogD($"编码器配置 {_fps} fps，保留时间轴 {_timebase.TimelineFps:0.###} fps");
				_colorFormat = attempts[i].ColorFormat;
				_imageInput = _colorFormat == PlaneLayout.Flexible;
				_semiPlanar = _colorFormat == PlaneLayout.Nv12;
				skipFirst = false;
				if (i > 0)
				{
					if (_fps != attempts[i - 1].Rate) AppDebug.LogD($"重试编码器配置 {_fps} fps");
					else if (string.Equals(wantEnc, attempts[i - 1].Encoder, StringComparison.Ordinal))
					{
						AppDebug.Log($"[编码重试] 改用 {PlaneLayout.Describe(_colorFormat)}");
					}
					else if (attempts[i].Software)
					{
						AppDebug.Log("[编码重试] 尝试系统软件编码器 " + wantEnc);
					}
					else
					{
						AppDebug.Log("[编码重试] 保持分辨率，尝试 " + wantEnc);
					}
				}
				ReleaseEncoder();
				try
				{
					_encoder = string.IsNullOrEmpty(wantEnc) ? MediaCodec.CreateEncoderByType(mime) : MediaCodec.CreateByCodecName(wantEnc);
					if (_encoder == null)
					{
						throw new InvalidOperationException("这台设备没有可用的视频编码器" + ((wantEnc != null) ? (" " + wantEnc) : ""));
					}
					// The codec may require a lower nominal rate. Budget bits for every
					// frame on the actual timeline and respect this encoder's own cap.
					int bitrateFps = Math.Max(_fps, (int)Math.Round(_timebase.TimelineFps));
					int requestedBitrate = Math.Max(bitrateFloor, TargetBitrate(_w, _h, bitrateFps, quality));
					int num2 = requestedBitrate;
					try
					{
						var range = _encoder.CodecInfo?.GetCapabilitiesForType(mime)?.VideoCapabilities?.BitrateRange;
						if (range?.Lower is Java.Lang.Integer lower && lower.IntValue() > 0)
							num2 = Math.Max(num2, lower.IntValue());
						if (range?.Upper is Java.Lang.Integer upper && upper.IntValue() > 0)
							num2 = Math.Min(num2, upper.IntValue());
					}
					catch (Exception ex) { AppDebug.LogD("编码码率范围不可用: " + ex.GetType().Name); }
					string bitrateNote = ((num2 != requestedBitrate) ? $" · 编码器码率范围调整 {requestedBitrate / 1000000.0:0.#}→{num2 / 1000000.0:0.#} Mbps" : "");
					using MediaFormat mediaFormat = MediaFormat.CreateVideoFormat(mime, _w, _h);
					mediaFormat.SetInteger("color-format", _colorFormat);
					mediaFormat.SetInteger("bitrate", num2);
					mediaFormat.SetInteger("frame-rate", _fps);
					mediaFormat.SetInteger("i-frame-interval", 2);
					string value2 = "厂商默认";
					try
					{
						MediaCodecInfo.EncoderCapabilities encoderCapabilities = _encoder.CodecInfo?.GetCapabilitiesForType(mime)?.EncoderCapabilities;
						if (encoderCapabilities != null)
						{
							if (SafeBitrateModeSupported(encoderCapabilities, BitrateMode.Vbr))
							{
								mediaFormat.SetInteger("bitrate-mode", 1);
								value2 = "VBR";
							}
						}
					}
					catch (Exception ex)
					{
						value2 = "VBR 设置失败:" + ex.GetType().Name;
					}
					AppDebug.LogD($"编码参数: {_w}×{_h} @{_fps}fps · 像素布局 {PlaneLayout.Describe(_colorFormat)} · {(double)num2 / 1000000.0:0.#} Mbps · {value2} · 导出质量 {VideoExportQuality.Name(quality)}{bitrateNote}{((i > 0) ? $"(第 {i + 1} 次尝试)" : "")} · 色彩 {_mat.Name} · {_colorOrigin}");
					_encoder.Configure(mediaFormat, null, null, MediaCodecConfigFlags.Encode);
					_encoder.Start();
					if (!_imageInput)
					{
						using var layout = _encoder.InputFormat;
						// A padded buffer cannot be submitted as packed I420/NV12.
						if (SafeTag(layout, "stride") > _w || SafeTag(layout, "slice-height") > _h)
						{
							_imageInput = true;
							_semiPlanar = false;
							AppDebug.LogD("[编码] 输入带行填充，按编码器提供的平面步幅写入");
						}
					}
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
						MediaCodecInfo.VideoCapabilities videoCapabilities = _encoder.CodecInfo?.GetCapabilitiesForType(mime)?.VideoCapabilities;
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
					AppDebug.LogD($"编码器 {text2} · {mime} · {num2/1000000.0:0.##} Mbps · {text3}");
				}
				catch (OperationCanceledException)
				{
					throw;
				}
				catch (Exception ex)
				{
					ct.ThrowIfCancellationRequested();
					lastEncoderName = DescribeEncoderName(_encoder);
					lastColorFormats = DescribeEncoderColorFormats(_encoder, mime);
					lastFailure = $"{wantEnc ?? "默认编码器"} 创建/配置/启动失败({ex.GetType().Name}: {ex.Message.Split('\n')[0]})";
					lastException = ex;
					AppDebug.Log($"[编码] {PlaneLayout.Describe(_colorFormat)}，{lastFailure}");
					ReleaseEncoder();
					continue;
				}
				// 首帧像素转换/打包属于源数据阶段:抛错直接传播,不能当编码器故障重试。
				ct.ThrowIfCancellationRequested();
				byte[] firstBytes = BuildFirstFrameBytes(firstDecoded, firstScaled, firstBitmap, firstPlanes);
				ct.ThrowIfCancellationRequested();
				bool gotFormat = false;
				double waited = 0.0;
				string prepFailure = null;
				Exception prepException = null;
				try
				{
					int num4;
					long inputDeadline = Environment.TickCount64 + 2500;
					do
					{
						ct.ThrowIfCancellationRequested();
						num4 = _encoder.DequeueInputBuffer(50000L);
					} while (num4 < 0 && Environment.TickCount64 < inputDeadline);
					if (num4 < 0) prepFailure = "等待首帧输入缓冲超时";
					if (num4 >= 0)
					{
						QueuePixels(num4, firstBytes, -1, 0L);
						skipFirst = true;
					}
					if (prepFailure == null)
					{
						long timestamp = Stopwatch.GetTimestamp();
						double num6 = -100.0;
						while (true)
						{
							ct.ThrowIfCancellationRequested();
							MediaCodecInfoState mediaCodecInfoState = (MediaCodecInfoState)_encoder.DequeueOutputBuffer(_bufferInfo, 50000L);
							if (mediaCodecInfoState == MediaCodecInfoState.OutputFormatChanged)
							{
								gotFormat = true;
								break;
							}
							if (mediaCodecInfoState != MediaCodecInfoState.TryAgainLater && mediaCodecInfoState != MediaCodecInfoState.OutputBuffersChanged && mediaCodecInfoState >= (MediaCodecInfoState)0)
							{
								_encoder.ReleaseOutputBuffer((int)mediaCodecInfoState, false);
							}
							waited = (double)(Stopwatch.GetTimestamp() - timestamp) / (double)Stopwatch.Frequency;
							if (waited - num6 >= 3.0)
							{
								num6 = waited;
								AppDebug.Log($"[编码] 等待输出格式，已用时 {waited:0.#} 秒");
							}
							if (waited > 12.0)
							{
								prepFailure = $"等待编码器输出格式超时(约 {waited:0.#} 秒)";
								break;
							}
						}
					}
				}
				catch (OperationCanceledException)
				{
					throw;
				}
				catch (Exception ex3)
				{
					ct.ThrowIfCancellationRequested();
					prepFailure = $"{wantEnc ?? "默认编码器"} 首帧/等待格式失败({ex3.GetType().Name}: {ex3.Message.Split('\n')[0]})";
					prepException = ex3;
				}
				if (!gotFormat)
				{
					lastEncoderName = DescribeEncoderName(_encoder);
					lastColorFormats = DescribeEncoderColorFormats(_encoder, mime);
					lastFailure = prepFailure ?? "编码器未返回输出格式";
					lastException = prepException;
					AppDebug.Log($"[编码] {wantEnc ?? "默认编码器"}，{PlaneLayout.Describe(_colorFormat)} 不可用({lastFailure})" + ((i + 1 < attempts.Count) ? " → 释放旧编码器并尝试下一个候选" : ""));
					ReleaseEncoder();
					continue;
				}
				formatWaitSeconds = waited;
				// 已收到输出格式:以下建立 muxer 轨道/音频/旋转并 Start。此阶段及之后出错直接抛出,不再换编码器重试。
				using MediaFormat outputFormat = _encoder.OutputFormat;
				StartMuxer(outputFormat, rotationDegrees, audioSource, ct);
				break;
			}
			// A device can also advertise a size but fail Configure/Start/first frame.
			// Only fall back before the video track is committed. No queues are replayed.
			int nominal = Math.Max(1, (int)Math.Round(_timebase.TimelineFps));
			if (!_muxerStarted && SoftwareHevc.Available &&
				VideoUpscalePolicy.FitsSoftwareHevc(_w, _h, nominal))
			{
				ct.ThrowIfCancellationRequested();
				ReleaseEncoder();
				MemoryGuard.Require(VideoUpscalePolicy.HevcReserve((long)_w * _h), "HEVC 软件编码");
				_colorFormat = PlaneLayout.I420;
				_imageInput = _semiPlanar = false;
				if (!preferSoftware)
					AppDebug.Log($"[编码] 系统编码器均未就绪，切换到内置 HEVC，保留 {_w}×{_h} 和目标时间轴");
				skipFirst = false;
				_software = new SoftwareHevc(_w, _h, nominal, quality,
					_mat.Standard == 1 || (_mat.Standard == 0 && Math.Max(_w, _h) >= 720),
					_mat.Range == 1, out var headers);
				using var format = MediaFormat.CreateVideoFormat("video/hevc", _w, _h);
				using var csd = ByteBuffer.Wrap(headers);
				format.SetByteBuffer("csd-0", csd);
				format.SetInteger("frame-rate", nominal);
				StartMuxer(format, rotationDegrees, audioSource, ct);
			}
			if (!_muxerStarted)
			{
				string message = $"无法启动视频编码器（{_w}×{_h}，目标 {_timebase.TimelineFps:0.###} fps）。"
					+ $"已尝试 {attempts.Count} 个配置，最后一次为 {lastEncoderName}，{PlaneLayout.Describe(_colorFormat)}。"
					+ lastFailure;
				AppDebug.LogD($"[编码] {message} 支持的像素布局 [{lastColorFormats}]");
				throw (lastException != null) ? new InvalidOperationException(message, lastException) : new InvalidOperationException(message);
			}
			AppDebug.LogD($"muxer 就绪 track={_trackIndex}(等编码器格式 {formatWaitSeconds:0.##} 秒)");
			_skipFirst = skipFirst;
			_timebase.Reset();
			if (skipFirst)
			{
				_timebase.NoteAlreadyQueuedFirst(0L);
			}
		}

		private void StartMuxer(MediaFormat outputFormat, int rotationDegrees, string? audioSource, CancellationToken ct)
		{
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
				_audioEx = new MediaExtractor();
				_audioEx.SetDataSource(audioSource);
				int video = -1;
				for (int j = 0; j < _audioEx.TrackCount; j++)
				{
					using var format = _audioEx.GetTrackFormat(j);
					string mime = format.GetString("mime") ?? "";
					if (video < 0 && mime.StartsWith("video/")) video = j;
					if (!mime.StartsWith("audio/")) continue;
					if (_audioSrcTrack < 0 || (format.ContainsKey("is-default") && format.GetInteger("is-default") == 1))
						_audioSrcTrack = j;
				}
				if (_audioSrcTrack < 0)
				{
					// Some extractors silently omit an unsupported stream. Never
					// publish a silent copy when the system can still see audio.
					bool hasAudio = false;
					try
					{
						using var metadata = new MediaMetadataRetriever();
						metadata.SetDataSource(audioSource);
						hasAudio = metadata.ExtractMetadata(MetadataKey.HasAudio) == "yes";
					}
					catch (Exception ex) { AppDebug.LogD($"音轨复核不可用：{ex.GetType().Name}"); }
					if (hasAudio) throw new IOException("系统无法读取原片音轨，请将音频转为 AAC 后重试。");
					AudioNote = "源文件没有音频轨(无声)";
					ReleaseExtractor(_audioEx);
					_audioEx = null;
				}
				else
				{
					if (video >= 0)
					{
						_audioEx.SelectTrack(video);
						_audioOriginUs = Math.Max(0, _audioEx.SampleTime);
						_audioEx.UnselectTrack(video);
					}
					using var audio = _audioEx.GetTrackFormat(_audioSrcTrack);
					_audioTrackIndex = AudioExport.AddTrack(_muxer, audio, out _convertAudio, out string note);
					if (_audioTrackIndex < 0) throw new IOException("无法添加音轨");
					AudioNote = note;
					AppDebug.Log("音频：" + note);
				}
			}
			ct.ThrowIfCancellationRequested();
			_muxer.Start();
			_muxerStarted = true;
		}

		private void ReleaseEncoder()
		{
			MediaCodec encoder = _encoder;
			_encoder = null;
			if (encoder == null)
			{
				return;
			}
			try
			{
				encoder.Stop();
			}
			catch
			{
			}
			try
			{
				encoder.Release();
			}
			catch
			{
			}
			finally
			{
				encoder.Dispose();
			}
		}

		private List<(string? Encoder, int ColorFormat, bool Software, int Rate, string Mime)> BuildEncodeAttempts()
		{
			var attempts = new List<(string?, int, bool, int, string)>();
			// Hardware first. Some codecs under-report throughput or reject a supported
			// rate at Configure. Retry nominal rates without changing frame count or PTS.
			foreach (var cap in GetVideoEncoderCapabilities())
			{
				if (cap.Video != null)
				{
					try { if (!cap.Video.IsSizeSupported(_w, _h) && !WasProbed(cap, _w, _h)) continue; }
					catch { /* Unknown capability: try Configure. */ }
				}
				var rates = new[] { _fps, 120, 60, 30, 24, 15 }.Where(f => f <= _fps).Distinct();
				int fallback = rates.FirstOrDefault(f => f < _fps && SupportsVideoSize(cap, _w, _h, f));
				if (fallback == 0 && _fps > 30) fallback = 30;
				foreach (int rate in new[] { _fps, fallback }.Where(f => f > 0).Distinct())
					foreach (int format in cap.Formats)
						attempts.Add((cap.Name, format, cap.Software, rate, cap.Mime));
			}
			if (attempts.Count == 0)
			{
				// Even a missing/negative capability report gets a real codec attempt.
				foreach (int rate in new[] { _fps, Math.Min(30, _fps) }.Distinct())
					foreach (int format in new[] { PlaneLayout.Nv12, PlaneLayout.I420, PlaneLayout.Flexible }) attempts.Add((null, format, false, rate, "video/avc"));
			}
			return attempts;
		}

		private byte[] BuildFirstFrameBytes(Bitmap? firstDecoded, SKBitmap? firstScaled, SKBitmap? firstBitmap, byte[]? firstPlanes)
		{
			if (firstPlanes != null)
			{
				return PackForEncoder(firstPlanes, 0);
			}
			if (firstBitmap != null)
			{
				_encoderScratch = SkiaToYuv420(firstScaled ?? firstBitmap, _semiPlanar, _mat, _encoderScratch);
				return _encoderScratch;
			}
			if (firstDecoded == null)
			{
				throw new InvalidOperationException("首帧解码失败");
			}
			return _semiPlanar ? BitmapToNv12(firstDecoded, _w, _h, _mat) : BitmapToI420(firstDecoded, _w, _h, _mat);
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
					FeedFrame(() => (!_semiPlanar) ? BitmapToI420(target, _w, _h, _mat) : BitmapToNv12(target, _w, _h, _mat), durations, i2, ct);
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
							FeedFrame(() => _encoderScratch = SkiaToYuv420(scaled, _semiPlanar, _mat, _encoderScratch), durations, i2, ct);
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
						FeedFrame(() => _encoderScratch = SkiaToYuv420(bmp, _semiPlanar, _mat, _encoderScratch), durations, i2, ct);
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

		private static SKBitmap ScaleTo(SKBitmap src, int w, int h, SKBitmap? reuse = null)
		{
			if (PixFastNative.Available && src.ColorType == SKColorType.Bgra8888 && src.AlphaType == SKAlphaType.Opaque)
			{
				SKBitmap target = reuse != null && reuse.Width == w && reuse.Height == h &&
					reuse.ColorType == SKColorType.Bgra8888 && reuse.AlphaType == SKAlphaType.Opaque
					? reuse
					: new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
				if (reuse != null && !ReferenceEquals(target, reuse))
				{
					reuse.Dispose();
				}
				nint srcPtr = src.GetPixels();
				nint dstPtr = target.GetPixels();
				int srcW = src.Width;
				int srcH = src.Height;
				int srcStride = src.RowBytes;
				int dstStride = target.RowBytes;
				RunRows(h, (long)w * (long)h, ConvParallel, delegate(int from, int to)
				{
					PixFastNative.alh_resize_bgra_rows(srcPtr, srcW, srcH, srcStride, dstPtr, w, h, dstStride, from, to);
				});
				GC.KeepAlive(src);
				GC.KeepAlive(target);
				return target;
			}
			if (reuse != null)
			{
				reuse.Dispose();
			}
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
				AppDebug.Log($"⚠ 第 {i + 1} 帧提交编码器失败（{why}），已保留原时间戳，后续同类事件计入汇总");
			}
		}

		private byte[]? _encoderScratch;
		private SKBitmap? _scaleScratch;
		private bool _reportedPlanar;

		private byte[] PackForEncoder(byte[] planes, int offset)
		{
			int area = checked(_w * _h);
			var target = _encoderScratch ??= new byte[checked(area * 3 / 2)];
			PlaneLayout.ForEncoder(planes.AsSpan(offset), target, area, _semiPlanar);
			return target;
		}

		private readonly double[] _duration = new double[1];

		// The queue owns both kinds of input until this call returns.
		internal void FeedBorrowed(SKBitmap? bmp, byte[]? planes, double duration, bool last, CancellationToken ct, bool repeatOutput = false)
		{
			ct.ThrowIfCancellationRequested();
			_duration[0] = duration;
			if (planes != null && !_reportedPlanar)
			{
				_reportedPlanar = true;
				AppDebug.LogD("ALH Frame YUV420 直通编码 " + (_semiPlanar ? "NV12" : "I420"));
			}
			if (BeginBatch(1, _duration) != 0) return;
			// The ordered queue marks only byte-identical, retained SR outputs.
			// Queue a new sample at this frame's own PTS without a second RGB → YUV conversion.
			if (repeatOutput && planes == null && _encoderScratch is { } previous)
			{
				FeedFrame(() => previous, _duration, 0, ct);
				return;
			}
			if (planes != null)
			{
				// Retain only the final frame in encoder layout for VFR tail holds.
				if (last) FeedFrame(() => PackForEncoder(planes, 0), _duration, 0, ct);
				else FeedFrame(() => planes, _duration, 0, ct, 0);
				return;
			}
			if (bmp.Width == _w && bmp.Height == _h)
			{
				FeedFrame(() => _encoderScratch = SkiaToYuv420(bmp, _semiPlanar, _mat, _encoderScratch), _duration, 0, ct);
				return;
			}
			_scaleScratch = ScaleTo(bmp, _w, _h, _scaleScratch);
			var scaledRef = _scaleScratch;
			FeedFrame(() => _encoderScratch = SkiaToYuv420(scaledRef, _semiPlanar, _mat, _encoderScratch), _duration, 0, ct);
		}

		// One writer for the first frame, normal frames and VFR tail samples.
		// Flexible YUV describes an Image, not a tightly packed byte order.
		private unsafe void QueuePixels(int index, byte[] source, int planarOffset, long ptsUs)
		{
			int luma = checked(_w * _h);
			int size = checked(luma * 3 / 2);
			int offset = Math.Max(0, planarOffset);
			if (source.Length - offset < size) throw new InvalidOperationException("编码源画面长度不足");
			var pixels = source.AsSpan(offset, size);
			if (_imageInput)
			{
				using var image = _encoder.GetInputImage(index)
					?? throw new InvalidOperationException("编码器未提供可写的 YUV 平面");
				var planes = image.GetPlanes();
				if (planes.Length != 3 || image.Width < _w || image.Height < _h ||
					planes[0].PixelStride != 1 || planes[1].PixelStride is not (1 or 2) ||
					planes[2].PixelStride is not (1 or 2))
					throw new InvalidOperationException("编码器未提供 8 位 YUV420 输入");
				int start = 0;
				foreach (var plane in planes)
				{
					int w = start == 0 ? _w : _w / 2, h = start == 0 ? _h : _h / 2;
					using var buffer = plane.Buffer;
					nint address = buffer.IsDirect ? buffer.GetDirectBufferAddress() : 0;
					if (address == 0 || buffer.IsReadOnly) throw new InvalidOperationException("编码器平面不可写");
					var target = new Span<byte>((byte*)address + buffer.Position(), buffer.Remaining());
					PlaneLayout.WritePlane(pixels[start..], w, h, target, plane.RowStride, plane.PixelStride);
					start += w*h;
				}
			}
			else
			{
				using var input = _encoder.GetInputBuffer(index)
					?? throw new InvalidOperationException("编码器未提供输入缓冲");
				input.Clear();
				if (input.Capacity() < size)
					throw new InvalidOperationException($"编码器输入缓冲不足，需 {size} 字节，可用 {input.Capacity()} 字节");
				nint address = input.IsDirect ? input.GetDirectBufferAddress() : 0;
				if (address != 0)
				{
					var target = new Span<byte>((void*)address, size);
					if (planarOffset >= 0) PlaneLayout.ForEncoder(pixels, target, luma, _semiPlanar);
					else pixels.CopyTo(target);
				}
				else if (planarOffset >= 0 && _semiPlanar)
				{
					input.Put(PackForEncoder(source, offset), 0, size);
				}
				else input.Put(source, offset, size);
				GC.KeepAlive(input);
			}
			_encoder.QueueInputBuffer(index, 0, size, ptsUs, MediaCodecBufferFlags.None);
		}

		private void FeedFrame(Func<byte[]> toYuv, IReadOnlyList<double>? durations, int i, CancellationToken ct, int planarOffset = -1)
		{
			if (_software != null)
			{
				if (planarOffset > 0) throw new InvalidOperationException("HEVC 需要单帧 I420 输入");
				_software.Write(toYuv(), _timebase.PeekNextPtsUs(), _muxer, _trackIndex, _bufferInfo, ct);
				_timebase.Commit(durations, i);
				FedFrames++;
				return;
			}
			int num = DequeueInputForTail(5000, ct);
			QueuePixels(num, toYuv(), planarOffset, _timebase.PeekNextPtsUs());
			_timebase.Commit(durations, i);
			DrainEncoderOutputsNonBlocking(ct, Environment.TickCount64 + 5000);
			FedFrames++;
		}

		private bool WriteOutput(int index)
		{
			try
			{
				if (_bufferInfo.Size > 0 && (_bufferInfo.Flags & MediaCodecBufferFlags.CodecConfig) == 0)
				{
					using var output = _encoder.GetOutputBuffer(index);
					_muxer.WriteSampleData(_trackIndex, output, _bufferInfo);
					JobMetrics.Encoded();
				}
				return (_bufferInfo.Flags & MediaCodecBufferFlags.EndOfStream) != 0;
			}
			finally { _encoder.ReleaseOutputBuffer(index, false); }
		}

		private void DrainEncoderOutputsNonBlocking(CancellationToken ct, long deadline)
		{
			for (int packet = 0; packet < 32; packet++)
			{
				CodecDeadline.Check(ct, Environment.TickCount64, deadline, "排空编码输出");
				int index = _encoder.DequeueOutputBuffer(_bufferInfo, 0L);
				if (index == (int)MediaCodecInfoState.TryAgainLater) return;
				if (index >= 0 && WriteOutput(index))
					throw new InvalidOperationException("编码器提前结束");
			}
		}

		private int DequeueInputForTail(long timeoutMs, CancellationToken ct)
		{
			long deadline = Environment.TickCount64 + timeoutMs;
			while (true)
			{
				CodecDeadline.Check(ct, Environment.TickCount64, deadline, "获取编码输入");
				int idx = _encoder.DequeueInputBuffer(20000L);
				if (idx >= 0) return idx;
				DrainEncoderOutputsNonBlocking(ct, deadline);
			}
		}

		public void Finish(string? lastFrame, CancellationToken ct)
		{
			ct.ThrowIfCancellationRequested();
			long presentationUs = _timebase.EndUs;
			List<long> tailPlan = _timebase.PlanTailHold();
			try
			{
				if (PreserveFrameCount)
				{
					AppDebug.LogD($"保留源帧数，尾帧结束时间 {presentationUs} μs");
				}
				else if (tailPlan.Count == 0)
				{
					if (_timebase.QueuedFrames > 0)
					{
						AppDebug.LogD($"尾部保持: 末帧 {_timebase.LastQueuedPtsUs / 1000000.0:0.####}s 起保持 {_timebase.TailHoldUs / 1000.0:0.#}ms,与上一间隔({_timebase.PrevDeltaUs / 1000.0:0.#}ms)一致,无需补帧(容器时长目标 {presentationUs / 1000000.0:0.###} 秒)");
					}
				}
				else if ((string.IsNullOrEmpty(lastFrame) && _encoderScratch == null) || _timebase.QueuedFrames <= 0)
				{
					AppDebug.Log($"⚠ 缺少尾部保持参考帧(末帧需保持 {_timebase.TailHoldUs / 1000.0:0.#}ms,应补 {tailPlan.Count} 帧):成片末尾时长可能偏差");
				}
				else
				{
					// Memory-mode tail was the last RGB frame fed; reuse its exact encoder bytes.
					using Bitmap bitmap = string.IsNullOrEmpty(lastFrame) ? null : DecodeToSize(lastFrame, _w, _h);
					if (bitmap == null && !string.IsNullOrEmpty(lastFrame))
					{
						AppDebug.Log("⚠ 尾部保持参考帧解码失败:成片末帧将按上一自然间隔收尾,时长可能与源片有偏差");
					}
					else
					{
						byte[] array = bitmap == null ? _encoderScratch : (_semiPlanar ? BitmapToNv12(bitmap, _w, _h, _mat) : BitmapToI420(bitmap, _w, _h, _mat));
						int queued = 0;
						for (int t = 0; t < tailPlan.Count; t++)
						{
							if (_software != null)
							{
								_software.Write(array, tailPlan[t], _muxer, _trackIndex, _bufferInfo, ct);
							}
							else
							{
								int num = DequeueInputForTail(5000, ct);
								QueuePixels(num, array, -1, tailPlan[t]);
								DrainEncoderOutputsNonBlocking(ct, Environment.TickCount64 + 5000);
							}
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
			catch (Exception ex) when (ex is not (OperationCanceledException or TimeoutException))
			{
				throw new InvalidOperationException("尾部编码失败", ex);
			}
			ct.ThrowIfCancellationRequested();
			if (_audioEx != null && _audioTrackIndex >= 0)
			{
				try
				{
					JobMetrics.Stage(_convertAudio ? "音频转 AAC" : "合并音频");
					int samples = _convertAudio
						? AudioExport.Convert(_muxer, _audioTrackIndex, _audioEx, _audioSrcTrack, _audioOriginUs, presentationUs, ct)
						: WriteAudioSamples(_muxer, _audioTrackIndex, _audioEx, _audioSrcTrack, _audioOriginUs, presentationUs, ct);
					if (samples == 0) throw new IOException("没有读到有效的音频样本");
					AudioNote += $" · {samples} 个样本";
				}
				catch (Exception error) when (error is not OperationCanceledException)
				{
					throw new IOException("无法保留原片声音，请先将音频转为 AAC 再试。" + error.Message, error);
				}
			}
			try
			{
				ReleaseExtractor(_audioEx);
			}
			catch
			{
			}
			_audioEx = null;
			JobMetrics.Stage("等待编码器结束");
			if (_software == null)
			{
				int eosIndex = DequeueInputForTail(5000, ct);
				_encoder.QueueInputBuffer(eosIndex, 0, 0, presentationUs, MediaCodecBufferFlags.EndOfStream);
				long deadline = Environment.TickCount64 + 20000;
				bool received = false;
				while (!received)
				{
					CodecDeadline.Check(ct, Environment.TickCount64, deadline, "等待编码 EOS");
					int index = _encoder.DequeueOutputBuffer(_bufferInfo, 100000L);
					if (index >= 0) received = WriteOutput(index);
				}
				ct.ThrowIfCancellationRequested();
				CodecDeadline.RequireComplete(eosIndex >= 0, received, _muxerStarted);
			}
			else if (!_muxerStarted || FedFrames == 0 || FedFrames != _timebase.QueuedFrames)
			{
				throw new InvalidOperationException("HEVC 软件编码未写完全部画面");
			}
			if (_muxerStarted)
			{
				// MediaMuxer MP4 uses a zero-sized EOS sample to specify the
				// duration of the last video sample without adding a picture.
				if ((PreserveFrameCount || _software != null) && _timebase.QueuedFrames > 0)
				{
					using var end = ByteBuffer.AllocateDirect(1);
					_bufferInfo.Set(0, 0, presentationUs, MediaCodecBufferFlags.EndOfStream);
					_muxer.WriteSampleData(_trackIndex, end, _bufferInfo);
				}
				_muxer.Stop();
			}
			ct.ThrowIfCancellationRequested();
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
				ReleaseExtractor(_audioEx);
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
			ReleaseEncoder();
			_software?.Dispose();
			_software = null;
			_scaleScratch?.Dispose();
			_scaleScratch = null;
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

	public const string FrameExt = ".png";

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
				return Math.Clamp(DeviceCapabilities.RifeThreads, 1, 6);
			}
			return Math.Clamp(ConvDegrees, 1, 8);
		}
	}

	public static string FrameFileName(int index)
	{
		return $"frame_{index:D5}{FrameExt}";
	}

	public static void SaveFrame(SKBitmap bmp, string path)
	{
		using SKImage sKImage = SKImage.FromBitmap(bmp);
		using SKData sKData = sKImage.Encode(SKEncodedImageFormat.Png, 100);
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

	private static void ReleaseExtractor(MediaExtractor? extractor)
	{
		if (extractor == null) return;
		try { extractor.Release(); }
		finally { extractor.Dispose(); }
	}

	private sealed class ExtractorOwner : IDisposable
	{
		internal readonly MediaExtractor Value = new();
		public void Dispose() => ReleaseExtractor(Value);
	}

	public static List<long> ReadSortedPts(string videoPath, int maxSamples = 100000)
	{
		List<long> list = new List<long>();
		try
		{
			using var owner = new ExtractorOwner();
			var mediaExtractor = owner.Value;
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
			using var owner = new ExtractorOwner();
			var mediaExtractor = owner.Value;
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

	public static (int w, int h) ProbeSize(string videoPath) => ProbeSize(videoPath, out _);

	internal static (int w, int h) ProbeSize(string videoPath, out long videoDurationUs)
	{
		videoDurationUs = 0;
		try
		{
			using var owner = new ExtractorOwner();
			var mediaExtractor = owner.Value;
			mediaExtractor.SetDataSource(videoPath);
			for (int i = 0; i < mediaExtractor.TrackCount; i++)
			{
				MediaFormat trackFormat = mediaExtractor.GetTrackFormat(i);
				string @string = trackFormat.GetString("mime");
				if (@string != null && @string.StartsWith("video/"))
				{
					try { videoDurationUs = trackFormat.GetLong("durationUs"); } catch { }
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
					try
					{
						if (trackFormat.ContainsKey("crop-right") && trackFormat.ContainsKey("crop-bottom"))
						{
							int left = trackFormat.ContainsKey("crop-left") ? trackFormat.GetInteger("crop-left") : 0;
							int top = trackFormat.ContainsKey("crop-top") ? trackFormat.GetInteger("crop-top") : 0;
							int cw = trackFormat.GetInteger("crop-right") - left + 1;
							int ch = trackFormat.GetInteger("crop-bottom") - top + 1;
							if (cw > 0 && ch > 0 && (item <= 0 || cw <= item) && (item2 <= 0 || ch <= item2))
							{
								item = cw;
								item2 = ch;
							}
						}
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
		bool useNative = parallel && PixFastNative.Available;
		RunRows(rows, (long)w * (long)rows, parallel, delegate(int from, int to)
		{
			if (useNative)
			{
				PixFastNative.alh_yuv_rows_to_bgra(yD, uD, vD, dst, w, yRow, yPix, uRow, uPix, vRow, vPix, yLen, uLen, vLen, m.Yk, m.Yo, m.Rv, m.Gu, m.Gv, m.Bu, from, to);
			}
			else
			{
				YuvRowsToBgra((byte*)yD, (byte*)uD, (byte*)vD, (byte*)dst, w, yRow, yPix, uRow, uPix, vRow, vPix, yLen, uLen, vLen, m, from, to);
			}
		});
	}

	private static unsafe void PackImage(Android.Media.Image image, int w, int h, byte[] target)
	{
		var planes = image.GetPlanes();
		if (planes.Length < 3) throw new InvalidOperationException("解码器缺少 YUV 平面");
		int offset = 0;
		for (int i = 0; i < 3; i++)
		{
			var p = planes[i];
			using var buffer = p.Buffer;
			int width = i == 0 ? w : w / 2, height = i == 0 ? h : h / 2;
			var address = buffer.IsDirect ? buffer.GetDirectBufferAddress() : IntPtr.Zero;
			if (address != IntPtr.Zero)
			{
				var data = new ReadOnlySpan<byte>((byte*)address + buffer.Position(), buffer.Remaining());
				PlaneLayout.Pack(data, p.RowStride, p.PixelStride, width, height, target.AsSpan(offset));
			}
			else
			{
				int length = buffer.Remaining();
				var temp = System.Buffers.ArrayPool<byte>.Shared.Rent(length);
				try
				{
					buffer.Get(temp, 0, length);
					PlaneLayout.Pack(temp.AsSpan(0, length), p.RowStride, p.PixelStride, width, height, target.AsSpan(offset));
				}
				finally { System.Buffers.ArrayPool<byte>.Shared.Return(temp); }
			}
			offset += width * height;
		}
	}

	private unsafe static void Yuv420ToBgra(Android.Media.Image image, SKBitmap bmp, int w, int h, ColorMat m)
	{
		if (bmp.GetPixels() == IntPtr.Zero || bmp.RowBytes != (long)w * 4 || bmp.Height != h)
			throw new InvalidOperationException("无法分配连续解码缓冲");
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
		using ByteBuffer buffer = plane.Buffer;
		using ByteBuffer buffer2 = plane2.Buffer;
		using ByteBuffer buffer3 = plane3.Buffer;
		int num = buffer.Remaining();
		int num2 = buffer2.Remaining();
		int num3 = buffer3.Remaining();
		// MediaCodec owns these direct planes until Image.Close. Row workers
		// join synchronously, so the three JNI copies are unnecessary.
		if (buffer.IsDirect && buffer2.IsDirect && buffer3.IsDirect)
		{
			nint ya = buffer.GetDirectBufferAddress(), ua = buffer2.GetDirectBufferAddress(), va = buffer3.GetDirectBufferAddress();
			if (ya != 0 && ua != 0 && va != 0 && rowStride > 0 && rowStride2 > 0 && rowStride3 > 0 &&
				pixelStride > 0 && pixelStride2 > 0 && pixelStride3 > 0 &&
				(long)rowStride * h + (long)w * pixelStride <= int.MaxValue &&
				(long)rowStride2 * h + (long)w * pixelStride2 <= int.MaxValue &&
				(long)rowStride3 * h + (long)w * pixelStride3 <= int.MaxValue)
			{
				YuvRowsDispatch(ya + buffer.Position(), ua + buffer2.Position(), va + buffer3.Position(), bmp.GetPixels(),
					w, h, rowStride, pixelStride, rowStride2, pixelStride2, rowStride3, pixelStride3, num, num2, num3, m, ConvParallel);
				GC.KeepAlive(planes);
				return;
			}
		}
		if (rowStride <= 0 || rowStride2 <= 0 || rowStride3 <= 0 ||
			pixelStride <= 0 || pixelStride2 <= 0 || pixelStride3 <= 0 ||
			(long)rowStride * h + (long)w * pixelStride > int.MaxValue ||
			(long)rowStride2 * h + (long)w * pixelStride2 > int.MaxValue ||
			(long)rowStride3 * h + (long)w * pixelStride3 > int.MaxValue)
			throw new InvalidOperationException("YUV 平面步幅异常");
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

	private static int WriteAudioSamples(MediaMuxer muxer, int audioTrackIndex, MediaExtractor ex, int srcTrack, long originUs, long maxPtsUs, CancellationToken ct)
	{
		int num = 0;
		int num2 = 0;
		int value = -1;
		long num3 = -1L;
		long num4 = -1L;
		long num5 = -1L;
		long previousPts = -1;
		using var bufferInfo = new MediaCodec.BufferInfo();
		using ByteBuffer byteBuffer = ByteBuffer.AllocateDirect(262144);
		int CopyPass(long passOriginUs, out int skippedNeg)
		{
			skippedNeg = 0;
			int written = 0;
			ex.SelectTrack(srcTrack);
			try { ex.SeekTo(0, MediaExtractorSeekTo.PreviousSync); } catch { }
			do
			{
				ct.ThrowIfCancellationRequested();
				JobPause.Wait(ct);
				// AAC priming samples may precede video time zero. Only the track
				// index signals end of input, a negative PTS is not necessarily EOS.
				if (ex.SampleTrackIndex < 0) break;
				long num6 = ex.SampleTime - passOriginUs;
				if (num6 < 0)
				{
					skippedNeg++;
					continue;
				}
				if (num6 >= maxPtsUs)
				{
					if (num3 < 0)
					{
						num3 = num6 - maxPtsUs;
					}
					break;
				}
				byteBuffer.Clear();
				int num7 = ex.ReadSampleData(byteBuffer, 0);
				if (num7 < 0)
				{
					break;
				}
				if (written == 0)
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
				JobMetrics.Audio();
				if (num4 < 0)
				{
					num4 = num6;
				}
				previousPts = num5;
				num5 = num6;
				written++;
			} while (ex.Advance());
			return written;
		}
		num = CopyPass(originUs, out int skippedNegative);
		if (num == 0 && originUs > 0 && skippedNegative > 0)
		{
			AppDebug.LogD($"音频直通按视频首帧偏移 {originUs / 1000.0:0.#}ms 未命中样本，回退按 0ms 重试");
			num2 = 0;
			num3 = -1L;
			num4 = -1L;
			num5 = -1L;
			previousPts = -1;
			num = CopyPass(0, out _);
		}
		if (num > 0)
		{
			AudioExport.FinishTrack(muxer, audioTrackIndex, previousPts, num5, maxPtsUs);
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
			AppDebug.Log($"音频直通未读取到样本（源轨 {srcTrack}）");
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

	private sealed class VideoEncoderCapability
	{
		internal string Name = "";
		internal string Mime = "video/avc";

		internal bool Software;

		internal int[] Formats = new int[] { 21, 19 };

		internal MediaCodecInfo.VideoCapabilities? Video;
	}

	private static readonly object _videoCapsLock = new object();

	private static List<VideoEncoderCapability>? _videoCaps;

	private static List<VideoEncoderCapability> GetVideoEncoderCapabilities()
	{
		lock (_videoCapsLock)
		{
			if (_videoCaps != null)
			{
				return _videoCaps;
			}
			// Prefer hardware; retain both Android software codecs before using the
			// bundled low-delay HEVC path for unsupported output geometries.
			_videoCaps = QueryVideoEncoderCapabilities("video/avc")
				.Concat(QueryVideoEncoderCapabilities("video/hevc"))
				.OrderBy(c => c.Software).ToList();
			return _videoCaps;
		}
	}

	private static List<VideoEncoderCapability> QueryVideoEncoderCapabilities(string mime)
	{
		List<VideoEncoderCapability> list = new List<VideoEncoderCapability>();
		try
		{
			foreach (MediaCodecInfo? info in AllCodecInfos())
			{
				if (info == null || !info.IsEncoder)
				{
					continue;
				}
				string name;
				try
				{
					name = info.Name ?? "";
				}
				catch
				{
					continue;
				}
				bool hasMime = false;
				try
				{
					string[]? types = info.GetSupportedTypes();
					if (types != null)
					{
						foreach (string type in types)
						{
							if (string.Equals(type, mime, StringComparison.OrdinalIgnoreCase))
							{
								hasMime = true;
								break;
							}
						}
					}
				}
				catch
				{
					continue;
				}
				if (!hasMime)
				{
					continue;
				}
				MediaCodecInfo.VideoCapabilities? video = null;
				int[] formats = new int[] { 21, 19 };
				bool formatsKnown = false;
				try
				{
					MediaCodecInfo.CodecCapabilities? caps = info.GetCapabilitiesForType(mime);
					if (caps != null)
					{
						video = caps.VideoCapabilities;
						IList<int>? colorFormats = caps.ColorFormats;
						if (colorFormats != null && colorFormats.Count > 0)
						{
							formatsKnown = true;
							formats = PlaneLayout.EncoderFormats(colorFormats);
						}
					}
				}
				catch
				{
				}
				if (formatsKnown && formats.Length == 0)
				{
					continue;
				}
				list.Add(new VideoEncoderCapability
				{
					Name = name,
					Mime = mime,
					Software = IsSoftwareVideoEncoder(info, name),
					Formats = formats,
					Video = video
				});
			}
		}
		catch (Exception ex)
		{
			AppDebug.Log("查询视频编码器能力失败: " + ex.GetType().Name + ": " + ex.Message.Split('\n')[0]);
		}
		if (list.Count > 1)
		{
			List<VideoEncoderCapability> orderedList = new List<VideoEncoderCapability>(list.Count);
			foreach (VideoEncoderCapability item in list)
			{
				if (!item.Software)
				{
					orderedList.Add(item);
				}
			}
			foreach (VideoEncoderCapability item2 in list)
			{
				if (item2.Software)
				{
					orderedList.Add(item2);
				}
			}
			return orderedList;
		}
		return list;
	}

	private static bool IsSoftwareVideoEncoder(MediaCodecInfo info, string name)
	{
		if (OperatingSystem.IsAndroidVersionAtLeast(29))
		{
			try
			{
				if (info.IsSoftwareOnly)
				{
					return true;
				}
				if (info.IsHardwareAccelerated)
				{
					return false;
				}
			}
			catch
			{
			}
		}
		return name.Contains("google", StringComparison.OrdinalIgnoreCase) || name.StartsWith("c2.android", StringComparison.OrdinalIgnoreCase);
	}

	private static bool SupportsVideoSize(VideoEncoderCapability cap, int w, int h, int fps)
	{
		if (w <= 0 || h <= 0 || fps <= 0)
		{
			return false;
		}
		MediaCodecInfo.VideoCapabilities? video = cap.Video;
		if (video == null)
		{
			return false;
		}
		try
		{
			return video.AreSizeAndRateSupported(w, h, fps);
		}
		catch
		{
			try
			{
				return video.IsSizeSupported(w, h);
			}
			catch
			{
				return false;
			}
		}
	}

	/// <summary>提前快照本机 AVC/HEVC byte-buffer 编码器能力(硬件优先);返回的检查器可反复调用,不再枚举编码器列表。</summary>
	internal static Func<int,int,bool>? CreateVideoSizeCheck(int fps)
	{
		int checkedFps = Math.Max(1, fps);
		List<VideoEncoderCapability> caps = GetVideoEncoderCapabilities();
		bool anyVideo = false;
		for (int i = 0; i < caps.Count; i++)
		{
			if (caps[i].Video != null)
			{
				anyVideo = true;
				break;
			}
		}
		if (!anyVideo)
		{
			return null;
		}
		return (int w, int h) =>
		{
			for (int j = 0; j < caps.Count; j++)
			{
				VideoEncoderCapability cap = caps[j];
				if (cap.Video != null && SupportsVideoSize(cap, w, h, checkedFps))
				{
					return true;
				}
			}
			return false;
		};
	}

	// A negative capabilities table need not mean a real Configure will fail.
	// Probe only the requested geometry, never every step in the size search.
	private static readonly object ProbeGate = new();
	private static (string Name, string Mime, int W, int H) _probed;
	private static bool WasProbed(VideoEncoderCapability cap, int w, int h)
	{
		lock (ProbeGate) return _probed == (cap.Name, cap.Mime, w, h);
	}

	internal static bool TryRequestedSize(int w, int h)
	{
		foreach (var cap in GetVideoEncoderCapabilities())
		{
			if (WasProbed(cap, w, h)) return true;
			if (cap.Software || cap.Formats.Length == 0) continue;
			MediaCodec? codec = null;
			try
			{
				using var format = MediaFormat.CreateVideoFormat(cap.Mime, w, h);
				format.SetInteger("color-format", cap.Formats[0]);
				format.SetInteger("frame-rate", 24);
				format.SetInteger("bitrate", 8000000);
				format.SetInteger("i-frame-interval", 1);
				codec = MediaCodec.CreateByCodecName(cap.Name);
				codec.Configure(format, null, null, MediaCodecConfigFlags.Encode);
				codec.Start();
				lock (ProbeGate) _probed = (cap.Name, cap.Mime, w, h);
				return true;
			}
			catch (Exception ex) { AppDebug.LogD($"尺寸实测 {cap.Name} {w}×{h}: {ex.Message}"); }
			finally
			{
				try { codec?.Stop(); } catch { }
				try { codec?.Release(); } catch { }
				codec?.Dispose();
			}
		}
		return false;
	}

	private static string DescribeEncoderName(MediaCodec? encoder)
	{
		if (encoder == null)
		{
			return "?";
		}
		try
		{
			return encoder.CodecInfo?.Name ?? "?";
		}
		catch
		{
			return "?";
		}
	}

	private static string DescribeEncoderColorFormats(MediaCodec? encoder, string mime)
	{
		if (encoder == null)
		{
			return "?";
		}
		try
		{
			MediaCodecInfo.CodecCapabilities codecCapabilities = encoder.CodecInfo?.GetCapabilitiesForType(mime);
			if (codecCapabilities?.ColorFormats != null)
			{
				return string.Join(",", codecCapabilities.ColorFormats);
			}
		}
		catch
		{
		}
		return "?";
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

	// Read the video track first. If the container omits its bitrate, use the
	// file average less any known audio rates. Never trust a tag above the whole file.
	internal static int SourceBitrate(string path, double duration)
	{
		if (!double.IsFinite(duration) || duration <= 0) return 0;
		try
		{
			double total = new FileInfo(path).Length * 8d / duration;
			long video = 0, audio = 0;
			using var extractor = new MediaExtractor();
			try
			{
				extractor.SetDataSource(path);
				for (int i = 0; i < extractor.TrackCount; i++)
				{
					using var format = extractor.GetTrackFormat(i);
					if (!format.ContainsKey("bitrate")) continue;
					string mime = format.GetString("mime") ?? "";
					int rate = Math.Max(0, format.GetInteger("bitrate"));
					if (mime.StartsWith("video/") && video == 0) video = rate;
					if (mime.StartsWith("audio/")) audio += rate;
				}
			}
			catch (Exception ex) { AppDebug.LogD("未读到原片轨道码率 " + ex.Message); }
			finally { extractor.Release(); }
			return (int)Math.Clamp(video > 0 ? Math.Min(total, video) : total - audio, 0, int.MaxValue);
		}
		catch { return 0; }
	}

	public static int TargetBitrate(int w, int h, int fps, bool high)
	{
		return TargetBitrate((long)w * (long)h, fps, high);
	}

	public static int TargetBitrate(long px, int fps, bool high)
	{
		return TargetBitrate(px, fps, VideoExportQuality.FromLegacy(high));
	}

	public static int TargetBitrate(int w, int h, int fps, int quality)
	{
		return TargetBitrate((long)w * (long)h, fps, quality);
	}

	public static int TargetBitrate(long px, int fps, int quality)
	{
		return VideoExportQuality.TargetBitrate(px, fps, quality);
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
	internal unsafe static void PlanarToBgra(byte[] yuv, int off, SKBitmap bmp, int w, int h, ColorMat? matrix = null)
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
			YuvRowsDispatch((nint)ptr2, (nint)(ptr2 + num), (nint)(ptr2 + num + num2), bmp.GetPixels(), w, h, w, 1, w / 2, 1, w / 2, 1, num, num2, num2, matrix ?? ColorMat.Default, ConvParallel);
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
		if (bmp.ColorType == SKColorType.Bgra8888 && bmp.RowBytes == width * 4)
		{
			Yuv420FromPixels(null, array, width, height, semiPlanar, m, ConvParallel, bmp.GetPixels());
			GC.KeepAlive(bmp);
			return array;
		}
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

	private static unsafe void Yuv420FromPixels(int[]? pixels, byte[] yuv, int w, int h, bool semiPlanar, ColorMat m, bool parallel, nint direct = 0)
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
		int pairRows = (h + 1) / 2;
		if (parallel && PixFastNative.Available)
		{
			int semi = semiPlanar ? 1 : 0;
			if (direct != 0)
			{
				fixed (byte* pYuv = yuv)
				{
					nint dstPtr = (nint)pYuv;
					RunRows(pairRows, (long)w * (long)h, true, delegate(int fromPair, int toPair)
					{
						PixFastNative.alh_bgra_rows_to_yuv420(direct, dstPtr, w, h, semi, yr, yg, yb, yo, ur, ug, ub, vr, vg, vb, fromPair, toPair);
					});
				}
			}
			else
			{
				fixed (int* pSrc = pixels)
				fixed (byte* pYuv = yuv)
				{
					nint srcPtr = (nint)pSrc;
					nint dstPtr = (nint)pYuv;
					RunRows(pairRows, (long)w * (long)h, true, delegate(int fromPair, int toPair)
					{
						PixFastNative.alh_bgra_rows_to_yuv420(srcPtr, dstPtr, w, h, semi, yr, yg, yb, yo, ur, ug, ub, vr, vg, vb, fromPair, toPair);
					});
				}
			}
			return;
		}
		RunRows(h, (long)w * (long)h, parallel, delegate(int from, int to)
		{
			for (int i = from; i < to; i++)
			{
				int num = i * w;
				for (int j = 0; j < w; j++)
				{
					int num2 = direct != 0 ? ((int*)direct)[num + j] : pixels[num + j];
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
					int at = num11 + Math.Min(num12 + 1, w - 1);
					int num13 = direct != 0 ? ((int*)direct)[at] : pixels[at];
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
				int num = 640;
				int num2 = 360;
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
