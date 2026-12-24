import AVFoundation
import CoreGraphics
import CoreMedia
import CoreVideo
import Foundation
import ImageIO
import Photos
import UIKit

// Media layer of the iOS port: log ring with the upstream privacy policy,
// job-spec parsing, thin wrappers over the shared C ABI (Native/alh_engine.h
// and Native/alh_api.h), still-image IO and the AVFoundation reader/writer
// pair used by both video pages. The job state machine lives in
// AlhJobEngine.swift; the Flutter channel contract lives in AlhChannel.swift.
//
// Upstream references (ALH-Pro-Mobile, GPL-3.0): Services/LogPrivacy.cs,
// Services/VideoUpscalePolicy.cs (export quality + approval geometry),
// Services/AudioPolicy.cs / AudioExport.cs (AAC passthrough vs transcode),
// Services/GallerySaver.cs (batch save + app-directory fallback),
// Services/AlhFlowService.cs (ALH Frame v2 ctx, managed dedup/scene flags).

enum AlhError: Error {
  case message(String)
  case cancelled

  var text: String {
    switch self {
    case .message(let value): return value
    case .cancelled: return "已停止"
    }
  }
}

func alhClamp(_ value: Int, _ low: Int, _ high: Int) -> Int {
  max(low, min(high, value))
}

func alhClampD(_ value: Double, _ low: Double, _ high: Double, _ fallback: Double) -> Double {
  value.isFinite ? max(low, min(high, value)) : fallback
}

// MARK: - Log ring + privacy filter (LogPrivacy.cs)

/// One policy for every record that can leave the process (status payload,
/// share sheet, exported file): a line that looks like it carries a file
/// name, path, URL, address or identifier is rejected whole, because a
/// provider error string can embed spaces and separators that make partial
/// redaction unsafe. Our own log lines are written to pass this filter
/// (sizes, counts and stage names only, never file names or paths).
final class AlhLog {
  static let shared = AlhLog()

  private let lock = NSLock()
  private var lines: [String] = []
  private var sequence: Int64 = 0
  private var pageLines: [[String]] = [[], [], []]
  private var currentPage = -1
  private let capacity = 2000

  private init() {}

  private static let unsafePatterns: [String] = [
    "://", "\\\\", "%2f", "%5c", "%3a", "%40", "%25",
    "(?:^|[\\s:：=\"'(\\[])/[^\\s/]",
    "/(?:data|storage|sdcard|mnt|home|users|tmp|private|system|proc|var|cache|files|documents|library|containers)/",
    "(?:content|file|mailto|tel|sms|https?):[^\\s]",
    "[\\w.+-]@[\\w-]+\\.",
    "\\.(?:mp4|m4v|mkv|webm|avi|mov|mpe?g|mp3|aac|m4a|wav|3gp|flv|wmv|m2?ts|gif|jpe?g|png|heif|heic|webp|img|avif|dng|tiff?|bmp|raw|log|txt|zip|json)(?![a-z0-9])",
    "(?:文件名|文件路径|路径|输入文件|输出文件|日志文件|设备|开始处理|作业开始|作业完成|作业取消|作业已取消|已清理未完成的输出|图片失败|退回系统解码)\\s*[:：=]",
    "(?:姓名|昵称|手机号?|电话|邮箱|身份证|账号|用户名|序列号|设备名|设备标识|口令|密钥|密码|令牌|微信号?|QQ号?)[\"']?\\s*[:：=]",
    "wxid_[a-z0-9]+",
    "(?:authorization|bearer|cookie|token|passw(?:or)?d|api[_-]?key|secret|signature|android[_ -]?id|device[_ -]?(?:id|name)|ssid|imei|imsi|serial(?:number)?|user[_-]?(?:name|id)?|file[_-]?name|path|email|phone|full[_-]?name|display[_-]?name)(?:[\"']?\\s*[:=：]|\\s+\\S+)",
    "(?:\\d{1,3}\\.){3}\\d{1,3}",
    "(?:[0-9a-f]{2}[:-]){5}[0-9a-f]{2}",
    "(?:[0-9a-f]{1,4}:){4,}",
    "[0-9a-f]{1,4}::[0-9a-f:]",
    "(?:\\d[ -]?){11}",
    "[0-9a-f]{24}",
    "[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}",
  ]

  private static let unsafeRegex: NSRegularExpression? = {
    let joined = unsafePatterns.joined(separator: "|")
    return try? NSRegularExpression(pattern: joined, options: [.caseInsensitive])
  }()

  static func isSafe(_ text: String) -> Bool {
    if text.trimmingCharacters(in: .whitespaces).isEmpty || text.count > 8192 { return false }
    if text.contains("\n") || text.contains("\r") || text.contains("\0") { return false }
    guard let regex = unsafeRegex else { return false }
    let range = NSRange(text.startIndex..., in: text)
    return regex.firstMatch(in: text, range: range) == nil
  }

  /// Filter free text (status message, error text) line by line. Returns an
  /// empty string when nothing survives; callers substitute a generic line.
  static func filterText(_ text: String) -> String {
    text.split(separator: "\n", omittingEmptySubsequences: false)
      .map(String.init)
      .filter { isSafe($0) }
      .joined(separator: "\n")
  }

  private static let timeFormatter: DateFormatter = {
    let formatter = DateFormatter()
    formatter.locale = Locale(identifier: "en_US_POSIX")
    formatter.dateFormat = "HH:mm:ss"
    return formatter
  }()

  /// Append one record. Unsafe records are dropped whole (upstream policy),
  /// so a stray provider error containing a path never reaches the UI or an
  /// exported log. Returns the stored line, or nil when rejected.
  @discardableResult
  func append(level: String, _ message: String) -> String? {
    let firstLine = message.split(separator: "\n", omittingEmptySubsequences: false)
      .first.map(String.init) ?? ""
    let line = "[\(AlhLog.timeFormatter.string(from: Date()))] · \(level) \(firstLine)"
    guard AlhLog.isSafe(line) else { return nil }
    lock.lock()
    sequence += 1
    lines.append(line)
    if lines.count > capacity { lines.removeFirst(lines.count - capacity) }
    if currentPage >= 0 && currentPage < pageLines.count {
      pageLines[currentPage].append(line)
      if pageLines[currentPage].count > 5 {
        pageLines[currentPage].removeFirst(pageLines[currentPage].count - 5)
      }
    }
    lock.unlock()
    return line
  }

  func info(_ message: String) { append(level: "信息", message) }
  func warn(_ message: String) { append(level: "警告", message) }
  func error(_ message: String) { append(level: "❌ 错误", message) }

  /// Open a per-page task tail (TaskLogTail.cs keeps the last 5 lines of the
  /// most recent job per page for the `history` status field).
  func beginTask(page: Int) {
    lock.lock()
    currentPage = page
    if page >= 0 && page < pageLines.count { pageLines[page] = [] }
    lock.unlock()
  }

  func endTask() {
    lock.lock()
    currentPage = -1
    lock.unlock()
  }

  func currentSequence() -> Int64 {
    lock.lock()
    defer { lock.unlock() }
    return sequence
  }

  /// Last `count` lines overall, or only those appended after `since`.
  func recent(_ count: Int, since: Int64? = nil) -> String {
    lock.lock()
    defer { lock.unlock() }
    var pool = lines
    if let since {
      let fresh = Int(sequence - since)
      if fresh <= 0 { return "" }
      pool = Array(lines.suffix(min(fresh, lines.count)))
    }
    return pool.suffix(count).joined(separator: "\n")
  }

  /// Per-page tails for the `history` field: one joined string per page.
  func history() -> [String] {
    lock.lock()
    defer { lock.unlock() }
    return pageLines.map { $0.joined(separator: "\n") }
  }

  func exportText() -> String {
    lock.lock()
    defer { lock.unlock() }
    if lines.isEmpty { return "还没有日志" }
    return lines.joined(separator: "\n") + "\n"
  }
}

// MARK: - Job spec (lib/engine.dart snapshot())

/// Parsed `start` payload. Field names and ranges mirror the Dart snapshot
/// and VideoJobSpec.Normalize() upstream; unknown fields are ignored.
struct AlhSpec {
  var page: Int = -1
  var files: [String] = []
  var jpeg: Bool = false
  var photoModel: Int = 0
  var repair: Int = 0

  // Shared video fields.
  var upscaleScale: Int = 2
  var vfrMode: Int = 1
  var exportQuality: Int = 2
  var highQuality: Bool = true

  // Page 0 post-processing (0..100, denoise 0..3).
  var denoise: Int = 0
  var sharpen: Int = 0
  var clarity: Int = 0
  var unsharp: Int = 0
  var dehaze: Int = 0
  var detail: Int = 0
  var deblur: Int = 0

  // Page 2 video upscale.
  var upscaleModel: Int = 0
  var upscaleTileSize: Int = 0
  var keepAudio: Bool = true

  // Page 1 interpolation.
  var interpFactor: Int = 2
  var interpEngine: Int = 0
  var alhTier: Int = 1
  var rifeModel: Int = 0
  var rifeQuality: Int = 0
  var rifeHalfResFlow: Int = 0
  var sceneCutEnabled: Bool = true
  var sceneCut: Int = 40
  var dedup: Bool = false
  var dedupLevel: Int = 0
  var dedupSmart: Int = 0
  var dedupAnime: Int = 0
  var dedupFps: Double = 12
  var dedupAlgo: Int = 0
  var dedupPhaseAlign: Bool = true
  var dedupSadThr: Double = 3
  var dedupSsimThr: Double = 0.97
  var dedupProtectSmallMotion: Bool = true
  var dedupHi: Int = 12
  var dedupLo: Int = 5
  var dedupFrac: Double = 0.33
  var dedupSceneThr: Double = 0.01

  init(payload: [String: Any]) {
    func intOf(_ dict: [String: Any], _ key: String, _ fallback: Int) -> Int {
      (dict[key] as? NSNumber)?.intValue ?? fallback
    }
    func doubleOf(_ dict: [String: Any], _ key: String, _ fallback: Double) -> Double {
      (dict[key] as? NSNumber)?.doubleValue ?? fallback
    }
    func boolOf(_ dict: [String: Any], _ key: String, _ fallback: Bool) -> Bool {
      if let value = dict[key] as? Bool { return value }
      if let value = dict[key] as? NSNumber { return value.boolValue }
      return fallback
    }

    page = intOf(payload, "page", -1)
    files = (payload["files"] as? [Any] ?? []).compactMap { $0 as? String }
    jpeg = boolOf(payload, "jpeg", false)
    photoModel = alhClamp(intOf(payload, "photoModel", 0), 0, 5)
    repair = alhClamp(intOf(payload, "repair", 0), 0, 5)

    let spec = payload["spec"] as? [String: Any] ?? [:]
    upscaleScale = alhClamp(intOf(spec, "UpscaleScale", 2), 2, 4)
    vfrMode = alhClamp(intOf(spec, "VfrMode", 1), 0, 2)
    // VideoExportQuality.Resolve: an explicit ExportQuality wins when it
    // agrees with HighQuality; a disagreeing pair comes from a legacy caller
    // that only mutated the bool.
    let qualitySet = spec["ExportQuality"] != nil
    let highSet = spec["HighQuality"] != nil
    let quality = alhClamp(intOf(spec, "ExportQuality", 2), 0, 3)
    let high = boolOf(spec, "HighQuality", true)
    if qualitySet && highSet {
      exportQuality = (quality >= 2) == high ? quality : (high ? 2 : 1)
    } else if qualitySet {
      exportQuality = quality
    } else if highSet {
      exportQuality = high ? 2 : 1
    } else {
      exportQuality = 2
    }
    highQuality = exportQuality >= 2

    denoise = alhClamp(intOf(spec, "Denoise", 0), 0, 3)
    sharpen = alhClamp(intOf(spec, "Sharpen", 0), 0, 100)
    clarity = alhClamp(intOf(spec, "Clarity", 0), 0, 100)
    unsharp = alhClamp(intOf(spec, "Unsharp", 0), 0, 100)
    dehaze = alhClamp(intOf(spec, "Dehaze", 0), 0, 100)
    detail = alhClamp(intOf(spec, "Detail", 0), 0, 100)
    deblur = alhClamp(intOf(spec, "Deblur", 0), 0, 100)

    upscaleModel = { let v = intOf(spec, "UpscaleModel", 0); return v == 4 ? 3 : alhClamp(v, 0, 3) }()
    upscaleTileSize = alhClamp(intOf(spec, "UpscaleTileSize", 0), 0, 1024)
    keepAudio = boolOf(spec, "KeepAudio", true)

    interpFactor = alhClamp(intOf(spec, "InterpFactor", 2), 2, 4)
    interpEngine = alhClamp(intOf(spec, "InterpEngine", 0), 0, 1)
    alhTier = alhClamp(intOf(spec, "AlhTier", 1), 0, 2)
    rifeModel = alhClamp(intOf(spec, "RifeModel", 0), 0, 1)
    rifeQuality = alhClamp(intOf(spec, "RifeQuality", 0), 0, 1)
    rifeHalfResFlow = alhClamp(intOf(spec, "RifeHalfResFlow", 0), 0, 1)
    sceneCutEnabled = boolOf(spec, "SceneCutEnabled", true)
    sceneCut = alhClamp(intOf(spec, "SceneCut", 40), 0, 100)
    dedup = boolOf(spec, "Dedup", false)
    dedupLevel = alhClamp(intOf(spec, "DedupLevel", 0), 0, 2)
    dedupSmart = alhClamp(intOf(spec, "DedupSmart", 0), 0, 2)
    dedupAnime = alhClamp(intOf(spec, "DedupAnime", 0), 0, 4)
    dedupFps = alhClampD(doubleOf(spec, "DedupFps", 12), 1, 120, 12)
    dedupAlgo = alhClamp(intOf(spec, "DedupAlgo", 0), 0, 3)
    dedupPhaseAlign = boolOf(spec, "DedupPhaseAlign", true)
    dedupSadThr = alhClampD(doubleOf(spec, "DedupSadThr", 3), 0.5, 10, 3)
    dedupSsimThr = alhClampD(doubleOf(spec, "DedupSsimThr", 0.97), 0.9, 0.999, 0.97)
    dedupProtectSmallMotion = boolOf(spec, "DedupProtectSmallMotion", true)
    dedupHi = alhClamp(intOf(spec, "DedupHi", 12), 4, 24)
    dedupLo = alhClamp(intOf(spec, "DedupLo", 5), 2, 10)
    dedupFrac = alhClampD(doubleOf(spec, "DedupFrac", 0.33), 0.1, 0.6, 0.33)
    dedupSceneThr = alhClampD(doubleOf(spec, "DedupSceneThr", 0.01), 0.001, 0.5, 0.01)
  }
}

// MARK: - RGBA frame

/// Tightly packed RGBA8 frame, the currency of every native call.
struct AlhFrame {
  var width: Int
  var height: Int
  var pixels: [UInt8]

  init(width: Int, height: Int, pixels: [UInt8]) {
    self.width = width
    self.height = height
    self.pixels = pixels
  }

  init(width: Int, height: Int) {
    self.init(width: width, height: height,
              pixels: [UInt8](repeating: 0, count: max(0, width * height * 4)))
  }

  var isValid: Bool { width > 0 && height > 0 && pixels.count >= width * height * 4 }
}

// MARK: - Native core wrappers (alh_engine.h / alh_api.h)

/// Return codes from alh_engine.h: 0 ok, 1 cancelled by caller flag,
/// negative on error. Spelled as literals so the Swift side does not depend
/// on how the anonymous C enum is imported.
enum AlhNativeCode {
  static let ok: Int32 = 0
  static let cancelled: Int32 = 1
}

enum AlhNative {
  private static let lock = NSLock()
  private static var modelDirApplied: String?
  private static var backendApplied: Int?
  private static var threadsApplied: Int?

  /// Models ship inside the bundle as models/upx + models/video; the native
  /// core wants the directory that contains models/. Fall back to
  /// Documents/models (sideloaded model packs) and say so in the log.
  static func prepareModelDir() {
    let fm = FileManager.default
    var chosen: String?
    var note = ""
    if let resource = Bundle.main.resourcePath {
      let models = (resource as NSString).appendingPathComponent("models")
      var isDir: ObjCBool = false
      if fm.fileExists(atPath: models, isDirectory: &isDir), isDir.boolValue {
        chosen = resource
        note = "模型目录为应用包内 models"
      }
    }
    if chosen == nil {
      let documents = fm.urls(for: .documentDirectory, in: .userDomainMask)[0]
      let models = documents.appendingPathComponent("models")
      var isDir: ObjCBool = false
      if fm.fileExists(atPath: models.path, isDirectory: &isDir), isDir.boolValue {
        chosen = documents.path
        note = "应用包内没有 models，改用文稿目录下的 models"
      } else if let resource = Bundle.main.resourcePath {
        chosen = resource
        note = "警告 找不到模型目录，推理会失败，请确认 models 已随包打包"
      }
    }
    guard let dir = chosen else { return }
    lock.lock()
    let changed = modelDirApplied != dir
    if changed { modelDirApplied = dir }
    lock.unlock()
    if changed {
      dir.withCString { alhios_set_model_dir($0) }
      AlhLog.shared.info(note)
    }
  }

  /// Perf gear 1/2/3 mapped to an inference thread budget. Upstream the gear
  /// also paces work between tiles for thermals; on iOS the thread budget is
  /// the lever that is safe to pull from here, so pacing is not replicated.
  static func threadsForGear(_ gear: Int) -> Int {
    let cores = max(1, ProcessInfo.processInfo.activeProcessorCount)
    switch alhClamp(gear, 1, 3) {
    case 1: return max(1, cores / 3)
    case 3: return min(8, cores)
    default: return alhClamp((cores * 2) / 3, 2, 8)
    }
  }

  /// Push persisted backend/gear settings into the native core. Called when
  /// settings change outside a job, and again when a job ends (changes made
  /// mid-job are deferred, mirroring FlutterEndpoint's pending settings,
  /// because backend setters reset native sessions).
  static func applySettingsFromDefaults() {
    prepareModelDir()
    let defaults = UserDefaults.standard
    let backend = alhClamp(
      defaults.object(forKey: "inference_backend") == nil
        ? 0 : defaults.integer(forKey: "inference_backend"), 0, 2)
    let gear = alhClamp(
      defaults.object(forKey: "perf_gear") == nil
        ? 2 : defaults.integer(forKey: "perf_gear"), 1, 3)
    let threads = threadsForGear(gear)
    // Hold the lock across the C calls: main-thread settings taps and
    // worker-thread job-end must never reset sessions concurrently.
    lock.lock()
    defer { lock.unlock() }
    let backendChanged = backendApplied != backend
    let threadsChanged = threadsApplied != threads
    backendApplied = backend
    threadsApplied = threads
    if backendChanged {
      alhios_set_backend(Int32(backend))
      alhios_reset_sessions()
      AlhLog.shared.info("推理后端已切换为 \(backend == 0 ? "自动" : backend == 1 ? "GPU" : "CPU")")
    }
    if threadsChanged {
      alhios_set_threads(Int32(threads))
      alh_set_threads(Int32(threads))
      AlhLog.shared.info("性能档位 \(gear)，推理线程 \(threads)")
    }
  }

  static func backendActiveText() -> String {
    switch alhios_backend_active() {
    case 1: return "GPU"
    case 2: return "CPU"
    default: return "未启动"
    }
  }

  private static func describe(_ code: Int32, _ what: String) -> AlhError {
    switch code {
    case AlhNativeCode.cancelled: return .cancelled
    case -2: return .message("\(what)失败：模型缺失或损坏，请确认模型已随包打包")
    case -4: return .message("\(what)失败：内存不足，请关闭其他应用后重试，或换小一点的素材")
    case -1: return .message("\(what)失败：参数不合法")
    default: return .message("\(what)失败（错误码 \(code)）")
    }
  }

  /// Photo (kind 0) / video (kind 1) upscale of one frame. `progress`, when
  /// given, is polled from a side queue while the synchronous native call
  /// runs, because the C progress pointer is updated between tiles.
  static func upscale(kind: Int, model: Int, scale: Int, tileCap: Int,
                      frame: AlhFrame, control: AlhJobControl,
                      progress: ((Double) -> Void)? = nil) throws -> AlhFrame {
    let outW = frame.width * scale
    let outH = frame.height * scale
    var out = AlhFrame(width: outW, height: outH)
    let progressPtr = control.progressPointer
    progressPtr.pointee = 0
    var polling = true
    let pollLock = NSLock()
    if let progress {
      DispatchQueue.global(qos: .utility).async {
        while true {
          Thread.sleep(forTimeInterval: 0.3)
          pollLock.lock()
          let alive = polling
          pollLock.unlock()
          if !alive { break }
          progress(Double(progressPtr.pointee))
        }
      }
    }
    let code: Int32 = frame.pixels.withUnsafeBufferPointer { input in
      out.pixels.withUnsafeMutableBufferPointer { output in
        alhios_upscale_rgba(Int32(kind), Int32(model), Int32(scale), Int32(tileCap),
                            input.baseAddress, Int32(frame.width), Int32(frame.height),
                            output.baseAddress,
                            UnsafePointer(control.cancelPointer), progressPtr)
      }
    }
    pollLock.lock()
    polling = false
    pollLock.unlock()
    if code != AlhNativeCode.ok { throw describe(code, "超分") }
    return out
  }

  static func rife(model: Int, quality: Int, halfResFlow: Int, t: Double,
                   from a: AlhFrame, to b: AlhFrame,
                   control: AlhJobControl) throws -> AlhFrame {
    var out = AlhFrame(width: a.width, height: a.height)
    let code: Int32 = a.pixels.withUnsafeBufferPointer { in0 in
      b.pixels.withUnsafeBufferPointer { in1 in
        out.pixels.withUnsafeMutableBufferPointer { output in
          alhios_rife_rgba(Int32(model), Int32(quality), Int32(halfResFlow), Float(t),
                           in0.baseAddress, in1.baseAddress,
                           Int32(a.width), Int32(a.height), output.baseAddress,
                           UnsafePointer(control.cancelPointer))
        }
      }
    }
    if code != AlhNativeCode.ok { throw describe(code, "RIFE 补帧") }
    return out
  }

  static func blurPrescaleFactor(frame: AlhFrame, repairMode: Int) -> Double {
    let factor: Float = frame.pixels.withUnsafeBufferPointer { input in
      alhios_blur_prescale_factor(input.baseAddress, Int32(frame.width),
                                  Int32(frame.height), Int32(repairMode))
    }
    return factor.isFinite ? Double(factor) : 1
  }

  static func resize(frame: AlhFrame, toWidth outW: Int, height outH: Int) throws -> AlhFrame {
    if frame.width == outW && frame.height == outH { return frame }
    var out = AlhFrame(width: outW, height: outH)
    let code: Int32 = frame.pixels.withUnsafeBufferPointer { input in
      out.pixels.withUnsafeMutableBufferPointer { output in
        alhios_resize_rgba(input.baseAddress, Int32(frame.width), Int32(frame.height),
                           output.baseAddress, Int32(outW), Int32(outH))
      }
    }
    if code != AlhNativeCode.ok { throw describe(code, "缩放") }
    return out
  }

  static func postprocess(frame: inout AlhFrame, spec: AlhSpec) {
    if spec.denoise == 0 && spec.sharpen == 0 && spec.clarity == 0 && spec.unsharp == 0
        && spec.dehaze == 0 && spec.detail == 0 && spec.deblur == 0 { return }
    frame.pixels.withUnsafeMutableBufferPointer { buffer in
      alhios_postprocess_rgba(buffer.baseAddress, Int32(frame.width), Int32(frame.height),
                              Int32(spec.denoise), Int32(spec.sharpen), Int32(spec.clarity),
                              Int32(spec.unsharp), Int32(spec.dehaze), Int32(spec.detail),
                              Int32(spec.deblur))
    }
  }

  static func frameStats(prev: AlhFrame, cur: AlhFrame, sadThr: Double) -> AlhiosFrameStats? {
    var stats = AlhiosFrameStats()
    let code: Int32 = prev.pixels.withUnsafeBufferPointer { p in
      cur.pixels.withUnsafeBufferPointer { c in
        alhios_frame_stats(p.baseAddress, c.baseAddress, Int32(cur.width),
                           Int32(cur.height), sadThr, &stats)
      }
    }
    return code == AlhNativeCode.ok ? stats : nil
  }

  /// 1 = duplicate of prev, 0 = new content, 2 = scene cut.
  static func dedupDecide(stats: AlhiosFrameStats, spec: AlhSpec) -> Int32 {
    var copy = stats
    var params = AlhiosDedupParams(
      level: Int32(spec.dedupLevel), smart: Int32(spec.dedupSmart),
      anime: Int32(spec.dedupAnime), fps: spec.dedupFps,
      algo: Int32(spec.dedupAlgo), phase_align: spec.dedupPhaseAlign ? 1 : 0,
      sad_thr: spec.dedupSadThr, ssim_thr: spec.dedupSsimThr,
      protect_small_motion: spec.dedupProtectSmallMotion ? 1 : 0,
      hi: Int32(spec.dedupHi), lo: Int32(spec.dedupLo),
      frac: spec.dedupFrac, scene_thr: spec.dedupSceneThr)
    return alhios_dedup_decide(&copy, &params)
  }

  static func isSceneCut(stats: AlhiosFrameStats, sceneCut: Int) -> Bool {
    var copy = stats
    return alhios_is_scene_cut(&copy, Int32(sceneCut)) != 0
  }
}

/// ALH Frame interpolation through the v2 ctx API. Dedup and scene-cut
/// decisions are managed by the job layer (which can see the whole
/// timeline), so the kernel is always created with ALH_F_DEDUP_OFF |
/// ALH_F_SCENE_OFF, exactly like AlhFlowService.ManagedDecisions upstream.
/// One ctx is single-threaded; the job engine owns one per video job.
final class AlhFrameKernel {
  private var ctx: OpaquePointer?
  private var ctxWidth = 0
  private var ctxHeight = 0
  private var ctxTier = -1
  private(set) var activeTier: Int

  init(tier: Int) {
    activeTier = alhClamp(tier, 0, 2)
  }

  deinit {
    if let ctx { alh_destroy(ctx) }
  }

  private func ensureContext(width: Int, height: Int, tier: Int) -> Bool {
    if ctx != nil && ctxWidth == width && ctxHeight == height && ctxTier == tier {
      return true
    }
    if let old = ctx {
      alh_destroy(old)
      ctx = nil
    }
    let gear = alhClamp(UserDefaults.standard.object(forKey: "perf_gear") == nil
      ? 2 : UserDefaults.standard.integer(forKey: "perf_gear"), 1, 3)
    var config = AlhConfig(
      abi_version: 2,
      struct_size: Int32(MemoryLayout<AlhConfig>.size),
      tier: Int32(tier),
      width: Int32(width),
      height: Int32(height),
      threads: Int32(AlhNative.threadsForGear(gear)),
      // ALH_F_DEDUP_OFF (1<<1) | ALH_F_SCENE_OFF (1<<3): managed decisions.
      flags: (1 << 1) | (1 << 3),
      scene_cut_thr: 0,
      dedup_thr: -1,
      reserved: (0, 0, 0, 0, 0, 0))
    ctx = alh_create(&config)
    if ctx == nil { return false }
    ctxWidth = width
    ctxHeight = height
    ctxTier = tier
    alh_reset_sequence(ctx)
    return true
  }

  /// Intermediate frames at the given phases t in (0,1). Odd dimensions are
  /// edge-padded to even for the YUV420p kernel and cropped back. A failed
  /// pair retries one tier lower, mirroring upstream tier downgrade.
  func interpolate(from a: AlhFrame, to b: AlhFrame, phases: [Double]) throws -> [AlhFrame] {
    if phases.isEmpty { return [] }
    let evenW = a.width + (a.width % 2)
    let evenH = a.height + (a.height % 2)
    let pa = try padded(a, width: evenW, height: evenH)
    let pb = try padded(b, width: evenW, height: evenH)
    var tier = activeTier
    while true {
      if let frames = tryOnce(pa: pa, pb: pb, phases: phases, tier: tier,
                              outWidth: a.width, outHeight: a.height) {
        if tier != activeTier {
          AlhLog.shared.warn("ALH Frame 已降挡到 \(tier) 档继续")
          activeTier = tier
        }
        return frames
      }
      if tier == 0 {
        throw AlhError.message("ALH Frame 补帧失败，请换 RIFE 引擎或小一点的素材重试")
      }
      tier -= 1
    }
  }

  private func padded(_ frame: AlhFrame, width: Int, height: Int) throws -> AlhFrame {
    if frame.width == width && frame.height == height { return frame }
    var out = AlhFrame(width: width, height: height)
    for y in 0..<height {
      let sy = min(y, frame.height - 1)
      for x in 0..<width {
        let sx = min(x, frame.width - 1)
        let s = (sy * frame.width + sx) * 4
        let d = (y * width + x) * 4
        out.pixels[d] = frame.pixels[s]
        out.pixels[d + 1] = frame.pixels[s + 1]
        out.pixels[d + 2] = frame.pixels[s + 2]
        out.pixels[d + 3] = frame.pixels[s + 3]
      }
    }
    return out
  }

  private func tryOnce(pa: AlhFrame, pb: AlhFrame, phases: [Double], tier: Int,
                       outWidth: Int, outHeight: Int) -> [AlhFrame]? {
    let w = pa.width
    let h = pa.height
    guard ensureContext(width: w, height: h, tier: tier), let ctx else { return nil }
    let ySize = w * h
    let cSize = (w / 2) * (h / 2)
    var y0 = [UInt8](repeating: 0, count: ySize)
    var u0 = [UInt8](repeating: 0, count: cSize)
    var v0 = [UInt8](repeating: 0, count: cSize)
    var y1 = [UInt8](repeating: 0, count: ySize)
    var u1 = [UInt8](repeating: 0, count: cSize)
    var v1 = [UInt8](repeating: 0, count: cSize)
    pa.pixels.withUnsafeBufferPointer { src in
      y0.withUnsafeMutableBufferPointer { y in
        u0.withUnsafeMutableBufferPointer { u in
          v0.withUnsafeMutableBufferPointer { v in
            alhios_rgba_to_yuv420p(src.baseAddress, Int32(w), Int32(h),
                                   y.baseAddress, u.baseAddress, v.baseAddress)
          }
        }
      }
    }
    pb.pixels.withUnsafeBufferPointer { src in
      y1.withUnsafeMutableBufferPointer { y in
        u1.withUnsafeMutableBufferPointer { u in
          v1.withUnsafeMutableBufferPointer { v in
            alhios_rgba_to_yuv420p(src.baseAddress, Int32(w), Int32(h),
                                   y.baseAddress, u.baseAddress, v.baseAddress)
          }
        }
      }
    }
    let frameBytes = ySize + 2 * cSize
    var out = [UInt8](repeating: 0, count: frameBytes * phases.count)
    let times = phases.map { Float($0) }
    let produced: Int32 = y0.withUnsafeBufferPointer { py0 in
      u0.withUnsafeBufferPointer { pu0 in
        v0.withUnsafeBufferPointer { pv0 in
          y1.withUnsafeBufferPointer { py1 in
            u1.withUnsafeBufferPointer { pu1 in
              v1.withUnsafeBufferPointer { pv1 in
                times.withUnsafeBufferPointer { pt in
                  out.withUnsafeMutableBufferPointer { po in
                    alh_interp_planes(ctx, py0.baseAddress, pu0.baseAddress, pv0.baseAddress,
                                      py1.baseAddress, pu1.baseAddress, pv1.baseAddress,
                                      Int32(phases.count), pt.baseAddress,
                                      po.baseAddress, po.count)
                  }
                }
              }
            }
          }
        }
      }
    }
    if produced != Int32(phases.count) { return nil }
    var frames: [AlhFrame] = []
    for index in 0..<phases.count {
      let base = index * frameBytes
      var rgba = [UInt8](repeating: 0, count: w * h * 4)
      out.withUnsafeBufferPointer { src in
        rgba.withUnsafeMutableBufferPointer { dst in
          alhios_yuv420p_to_rgba(src.baseAddress! + base,
                                 src.baseAddress! + base + ySize,
                                 src.baseAddress! + base + ySize + cSize,
                                 Int32(w), Int32(h), dst.baseAddress)
        }
      }
      var frame = AlhFrame(width: w, height: h, pixels: rgba)
      if w != outWidth || h != outHeight {
        // Crop the padded edge back off.
        var cropped = AlhFrame(width: outWidth, height: outHeight)
        for y in 0..<outHeight {
          let s = y * w * 4
          let d = y * outWidth * 4
          cropped.pixels.replaceSubrange(d..<(d + outWidth * 4),
                                         with: frame.pixels[s..<(s + outWidth * 4)])
        }
        frame = cropped
      }
      frames.append(frame)
    }
    return frames
  }
}

// MARK: - Export quality (VideoExportQuality upstream)

enum AlhExportQuality {
  static func name(_ quality: Int) -> String {
    switch alhClamp(quality, 0, 3) {
    case 0: return "低"
    case 1: return "中"
    case 2: return "高"
    default: return "极高"
    }
  }

  /// Bits per pixel per frame, identical factors to upstream.
  static func bitrateFactor(_ quality: Int) -> Double {
    switch alhClamp(quality, 0, 3) {
    case 0: return 0.04
    case 1: return 0.07
    case 2: return 0.14
    default: return 0.24
    }
  }

  static func targetBitrate(pixels: Int64, fps: Int, quality: Int) -> Int {
    let floor: Double
    switch alhClamp(quality, 0, 3) {
    case 0: floor = 1_000_000
    case 1: floor = 2_000_000
    case 2: floor = 3_000_000
    default: floor = 4_000_000
    }
    let raw = Double(pixels) * Double(max(1, fps)) * bitrateFactor(quality)
    return Int(min(max(raw, floor), Double(Int32.max)))
  }

  /// High-bitrate sources keep a floor under interpolation export so the
  /// added frames are not starved (upstream InterpolationFloor).
  static func interpolationFloor(sourceBits: Int, factor: Int, quality: Int) -> Int {
    if sourceBits <= 0 || quality < 2 { return 0 }
    let increment = quality >= 3 ? 0.35 : 0.20
    let value = Double(sourceBits) * (1 + increment * Double(max(1, factor) - 1))
    return Int(min(value, Double(Int32.max)))
  }
}

// MARK: - Still image IO

enum AlhImageIO {
  /// Decode the first frame of an image file to RGBA with EXIF orientation
  /// baked in. CoreGraphics contexts are premultiplied; transparent pixels
  /// are un-premultiplied afterwards so the model and PNG encoder see the
  /// original colour values.
  static func decode(url: URL) throws -> AlhFrame {
    guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
          CGImageSourceGetCount(source) > 0,
          let cgImage = CGImageSourceCreateImageAtIndex(source, 0, nil) else {
      throw AlhError.message("无法读取这张图片，请换一张或重新选择")
    }
    var orientation = UIImage.Orientation.up
    if let props = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [String: Any],
       let raw = (props[kCGImagePropertyOrientation as String] as? NSNumber)?.uint32Value {
      // EXIF orientation values 1...8 use a different numbering than
      // UIImage.Orientation, so map explicitly.
      orientation = exifOrientation(raw)
    }
    let image = UIImage(cgImage: cgImage, scale: 1, orientation: orientation)
    let width = Int(image.size.width.rounded())
    let height = Int(image.size.height.rounded())
    guard width > 0, height > 0 else {
      throw AlhError.message("无法读取这张图片，请换一张或重新选择")
    }
    // Bake orientation into pixels at scale 1 (the renderer would otherwise
    // use the screen scale and change the pixel dimensions).
    let format = UIGraphicsImageRendererFormat()
    format.scale = 1
    format.opaque = false
    let upright = UIGraphicsImageRenderer(
      size: CGSize(width: width, height: height), format: format
    ).image { _ in
      image.draw(in: CGRect(x: 0, y: 0, width: width, height: height))
    }
    guard let uprightCG = upright.cgImage else {
      throw AlhError.message("图片解码失败，内存可能不足")
    }
    var frame = AlhFrame(width: width, height: height)
    let bitmapInfo = CGImageAlphaInfo.premultipliedLast.rawValue
      | CGBitmapInfo.byteOrder32Big.rawValue
    let drawn: Bool = frame.pixels.withUnsafeMutableBufferPointer { buffer in
      guard let context = CGContext(data: buffer.baseAddress, width: width, height: height,
                                    bitsPerComponent: 8, bytesPerRow: width * 4,
                                    space: CGColorSpaceCreateDeviceRGB(),
                                    bitmapInfo: bitmapInfo) else { return false }
      // CGContext origin is bottom-left; flip so the buffer is top-down.
      context.translateBy(x: 0, y: CGFloat(height))
      context.scaleBy(x: 1, y: -1)
      context.draw(uprightCG, in: CGRect(x: 0, y: 0, width: width, height: height))
      return true
    }
    guard drawn else { throw AlhError.message("图片解码失败，内存可能不足") }
    unpremultiply(&frame)
    return frame
  }

  private static func exifOrientation(_ raw: UInt32) -> UIImage.Orientation {
    switch raw {
    case 2: return .upMirrored
    case 3: return .down
    case 4: return .downMirrored
    case 5: return .leftMirrored
    case 6: return .right
    case 7: return .rightMirrored
    case 8: return .left
    default: return .up
    }
  }

  private static func unpremultiply(_ frame: inout AlhFrame) {
    for index in stride(from: 0, to: frame.pixels.count, by: 4) {
      let alpha = Int(frame.pixels[index + 3])
      if alpha == 0 || alpha == 255 { continue }
      for channel in 0..<3 {
        let value = Int(frame.pixels[index + channel]) * 255 / alpha
        frame.pixels[index + channel] = UInt8(min(255, value))
      }
    }
  }

  static func hasAlpha(_ frame: AlhFrame) -> Bool {
    stride(from: 3, to: frame.pixels.count, by: 4).contains { frame.pixels[$0] != 255 }
  }

  /// Encode to PNG (alpha preserved) or JPEG quality 92 (upstream SaveBmp),
  /// compositing transparency over white for JPEG, which has no alpha.
  static func encode(frame: AlhFrame, jpeg: Bool) throws -> Data {
    var source = frame
    if jpeg && hasAlpha(source) {
      for index in stride(from: 0, to: source.pixels.count, by: 4) {
        let alpha = Int(source.pixels[index + 3])
        if alpha == 255 { continue }
        for channel in 0..<3 {
          let value = (Int(source.pixels[index + channel]) * alpha + 255 * (255 - alpha)) / 255
          source.pixels[index + channel] = UInt8(value)
        }
        source.pixels[index + 3] = 255
      }
    }
    guard let image = makeUIImage(frame: source) else {
      throw AlhError.message("图片编码失败，内存可能不足")
    }
    let data = jpeg ? image.jpegData(compressionQuality: 0.92) : image.pngData()
    guard let data else { throw AlhError.message("图片编码失败，内存可能不足") }
    return data
  }

  static func makeUIImage(frame: AlhFrame) -> UIImage? {
    let data = Data(frame.pixels)
    guard let provider = CGDataProvider(data: data as CFData) else { return nil }
    let bitmapInfo = CGBitmapInfo(rawValue: CGImageAlphaInfo.last.rawValue
      | CGBitmapInfo.byteOrder32Big.rawValue)
    guard let cgImage = CGImage(width: frame.width, height: frame.height,
                                bitsPerComponent: 8, bitsPerPixel: 32,
                                bytesPerRow: frame.width * 4,
                                space: CGColorSpaceCreateDeviceRGB(),
                                bitmapInfo: bitmapInfo, provider: provider,
                                decode: nil, shouldInterpolate: false,
                                intent: .defaultIntent) else { return nil }
    return UIImage(cgImage: cgImage)
  }
}

// MARK: - Gallery save (GallerySaver.cs)

enum AlhGallery {
  struct Outcome {
    var savedToGallery: Int
    var savedToDocuments: Int
  }

  /// Save finished files to the photo library; anything the library refuses
  /// (permission denied, unsupported container) falls back to
  /// Documents/ALH Pro so a completed job is never silently lost.
  static func saveBatch(urls: [URL], video: Bool,
                        progress: (Int, Int) -> Void) -> Outcome {
    var gallery = 0
    var documents = 0
    let stamp = stampText()
    for (index, url) in urls.enumerated() {
      progress(index + 1, urls.count)
      let ext = url.pathExtension.isEmpty ? (video ? "mp4" : "png") : url.pathExtension
      let name = String(format: "ALHPro_%@_%02d.%@", stamp, index + 1, ext)
      if saveOneToGallery(url: url, video: video) {
        gallery += 1
      } else if saveOneToDocuments(url: url, name: name) {
        documents += 1
        AlhLog.shared.warn("相册保存失败，已改存到应用文稿目录")
      } else {
        AlhLog.shared.error("保存成品失败，请检查剩余空间")
      }
    }
    return Outcome(savedToGallery: gallery, savedToDocuments: documents)
  }

  private static func stampText() -> String {
    let formatter = DateFormatter()
    formatter.locale = Locale(identifier: "en_US_POSIX")
    formatter.dateFormat = "yyyyMMdd_HHmmss_SSS"
    return formatter.string(from: Date())
  }

  private static func saveOneToGallery(url: URL, video: Bool) -> Bool {
    let auth = DispatchSemaphore(value: 0)
    var allowed = false
    PHPhotoLibrary.requestAuthorization(for: .addOnly) { status in
      allowed = status == .authorized || status == .limited
      auth.signal()
    }
    auth.wait()
    guard allowed else { return false }
    let done = DispatchSemaphore(value: 0)
    var ok = false
    PHPhotoLibrary.shared().performChanges {
      let request = PHAssetCreationRequest.forAsset()
      request.addResource(with: video ? .video : .photo, fileURL: url, options: nil)
    } completionHandler: { success, _ in
      ok = success
      done.signal()
    }
    done.wait()
    return ok
  }

  private static func saveOneToDocuments(url: URL, name: String) -> Bool {
    let fm = FileManager.default
    let dir = fm.urls(for: .documentDirectory, in: .userDomainMask)[0]
      .appendingPathComponent("ALH Pro", isDirectory: true)
    do {
      try fm.createDirectory(at: dir, withIntermediateDirectories: true)
      var destination = dir.appendingPathComponent(name)
      var counter = 1
      while fm.fileExists(atPath: destination.path) {
        let stem = (name as NSString).deletingPathExtension
        let ext = (name as NSString).pathExtension
        destination = dir.appendingPathComponent("\(stem)_\(counter).\(ext)")
        counter += 1
      }
      try fm.copyItem(at: url, to: destination)
      return true
    } catch {
      return false
    }
  }
}

// MARK: - Video probe

struct AlhVideoInfo {
  var displayWidth: Int
  var displayHeight: Int
  var fps: Double
  var durationSeconds: Double
  var estimatedFrames: Int
  var sourceBitrate: Int
  var hasAudio: Bool
  var rotation: AlhRotation
}

enum AlhRotation {
  case none, rotate90CW, rotate180, rotate90CCW, flipHorizontal, flipVertical

  init(transform: CGAffineTransform) {
    let a = Int(transform.a.rounded())
    let b = Int(transform.b.rounded())
    let c = Int(transform.c.rounded())
    let d = Int(transform.d.rounded())
    switch (a, b, c, d) {
    case (0, 1, -1, 0): self = .rotate90CW
    case (0, -1, 1, 0): self = .rotate90CCW
    case (-1, 0, 0, -1): self = .rotate180
    case (-1, 0, 0, 1): self = .flipHorizontal
    case (1, 0, 0, -1): self = .flipVertical
    default: self = .none
    }
  }

  var swapsAxes: Bool { self == .rotate90CW || self == .rotate90CCW }

  /// Bake the track transform into pixels so the writer can stay identity.
  func apply(to frame: AlhFrame) -> AlhFrame {
    if self == .none { return frame }
    let w = frame.width
    let h = frame.height
    let outW = swapsAxes ? h : w
    let outH = swapsAxes ? w : h
    var out = AlhFrame(width: outW, height: outH)
    for y in 0..<outH {
      for x in 0..<outW {
        let sx: Int
        let sy: Int
        switch self {
        case .rotate90CW: sx = y; sy = h - 1 - x
        case .rotate90CCW: sx = w - 1 - y; sy = x
        case .rotate180: sx = w - 1 - x; sy = h - 1 - y
        case .flipHorizontal: sx = w - 1 - x; sy = y
        case .flipVertical: sx = x; sy = h - 1 - y
        case .none: sx = x; sy = y
        }
        let s = (sy * w + sx) * 4
        let d = (y * outW + x) * 4
        out.pixels[d] = frame.pixels[s]
        out.pixels[d + 1] = frame.pixels[s + 1]
        out.pixels[d + 2] = frame.pixels[s + 2]
        out.pixels[d + 3] = 255
      }
    }
    return out
  }
}

enum AlhVideoProbe {
  static func probe(url: URL) throws -> (asset: AVURLAsset, info: AlhVideoInfo) {
    let asset = AVURLAsset(url: url)
    guard let track = asset.tracks(withMediaType: .video).first else {
      throw AlhError.message("无法读取视频信息，请检查原片能否正常播放")
    }
    let natural = track.naturalSize
    let rotation = AlhRotation(transform: track.preferredTransform)
    let width = Int(abs(natural.width).rounded())
    let height = Int(abs(natural.height).rounded())
    guard width >= 2, height >= 2 else {
      throw AlhError.message("无法读取视频尺寸，请检查原片能否正常播放")
    }
    let duration = asset.duration.isNumeric ? max(0, asset.duration.seconds) : 0
    var fps = Double(track.nominalFrameRate)
    if !fps.isFinite || fps <= 0 { fps = 30 }
    fps = min(fps, 240)
    let frames = duration > 0 ? max(1, Int((duration * fps).rounded())) : 0
    let info = AlhVideoInfo(
      displayWidth: rotation.swapsAxes ? height : width,
      displayHeight: rotation.swapsAxes ? width : height,
      fps: fps,
      durationSeconds: duration,
      estimatedFrames: frames,
      sourceBitrate: Int(track.estimatedDataRate.rounded()),
      hasAudio: !asset.tracks(withMediaType: .audio).isEmpty,
      rotation: rotation)
    return (asset, info)
  }
}

// MARK: - Video reader (BGRA decode, source timestamps preserved)

final class AlhVideoReader {
  private let reader: AVAssetReader
  private let output: AVAssetReaderTrackOutput
  private let rotation: AlhRotation
  /// Presentation times are normalised so the first video frame is t=0.
  let timeOffset: CMTime
  private(set) var framesRead = 0

  init(asset: AVURLAsset, rotation: AlhRotation) throws {
    guard let track = asset.tracks(withMediaType: .video).first else {
      throw AlhError.message("无法读取视频信息，请检查原片能否正常播放")
    }
    self.rotation = rotation
    timeOffset = track.timeRange.start.isNumeric ? track.timeRange.start : .zero
    do {
      reader = try AVAssetReader(asset: asset)
    } catch {
      throw AlhError.message("无法打开视频解码器，请检查原片能否正常播放")
    }
    let settings: [String: Any] = [
      kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA,
    ]
    output = AVAssetReaderTrackOutput(track: track, outputSettings: settings)
    output.alwaysCopiesSampleData = false
    guard reader.canAdd(output) else {
      throw AlhError.message("无法打开视频解码器，请检查原片能否正常播放")
    }
    reader.add(output)
    guard reader.startReading() else {
      throw AlhError.message("视频解码启动失败，请检查原片能否正常播放")
    }
  }

  /// Next decoded frame in display orientation with its normalised source
  /// timestamp (VFR timelines survive untouched), or nil at end of stream.
  func nextFrame() throws -> (frame: AlhFrame, pts: CMTime)? {
    guard let sample = output.copyNextSampleBuffer() else {
      if reader.status == .failed {
        throw AlhError.message("视频解码失败，原片可能已损坏")
      }
      return nil
    }
    guard let pixelBuffer = CMSampleBufferGetImageBuffer(sample) else {
      return try nextFrame()
    }
    let rawPts = CMSampleBufferGetPresentationTimeStamp(sample)
    let pts = rawPts.isNumeric ? CMTimeSubtract(rawPts, timeOffset) : .zero
    let frame = try AlhVideoReader.rgba(from: pixelBuffer)
    framesRead += 1
    return (rotation.apply(to: frame), pts)
  }

  func cancel() {
    if reader.status == .reading { reader.cancelReading() }
  }

  static func rgba(from pixelBuffer: CVPixelBuffer) throws -> AlhFrame {
    let width = CVPixelBufferGetWidth(pixelBuffer)
    let height = CVPixelBufferGetHeight(pixelBuffer)
    guard width > 0, height > 0 else {
      throw AlhError.message("视频解码失败，原片可能已损坏")
    }
    CVPixelBufferLockBaseAddress(pixelBuffer, .readOnly)
    defer { CVPixelBufferUnlockBaseAddress(pixelBuffer, .readOnly) }
    guard let base = CVPixelBufferGetBaseAddress(pixelBuffer) else {
      throw AlhError.message("视频解码失败，原片可能已损坏")
    }
    let rowBytes = CVPixelBufferGetBytesPerRow(pixelBuffer)
    var frame = AlhFrame(width: width, height: height)
    let source = base.assumingMemoryBound(to: UInt8.self)
    frame.pixels.withUnsafeMutableBufferPointer { dst in
      guard let out = dst.baseAddress else { return }
      for y in 0..<height {
        let srcRow = source + y * rowBytes
        let dstRow = out + y * width * 4
        for x in 0..<width {
          let s = x * 4
          dstRow[s] = srcRow[s + 2]
          dstRow[s + 1] = srcRow[s + 1]
          dstRow[s + 2] = srcRow[s]
          dstRow[s + 3] = 255
        }
      }
    }
    return frame
  }
}

// MARK: - Video writer (VideoToolbox H.264/HEVC + audio)

/// AVAssetWriter session. Video frames are appended by the job worker with
/// explicit presentation times; audio is pumped concurrently on its own
/// queue so the writer never starves one track while inference blocks the
/// other. Audio policy mirrors upstream AudioExport: an AAC track with a
/// valid config is passed through compressed and untouched; anything else
/// is decoded to PCM and re-encoded as AAC-LC (max 48 kHz, channels kept,
/// bitrate 128 kbps per channel capped at 256 kbps).
final class AlhVideoWriter {
  private let writer: AVAssetWriter
  private let videoInput: AVAssetWriterInput
  private let adaptor: AVAssetWriterInputPixelBufferAdaptor
  private let audioInput: AVAssetWriterInput?
  private let audioReader: AVAssetReader?
  private let audioOutput: AVAssetReaderTrackOutput?
  private let audioOffset: CMTime
  private let audioDone = DispatchSemaphore(value: 0)
  private var audioError: String?
  private var audioStarted = false
  private(set) var framesWritten = 0
  let codecName: String
  let audioNote: String

  init(url: URL, width: Int, height: Int, fps: Double, quality: Int,
       bitrateFloor: Int, asset: AVURLAsset, keepAudio: Bool,
       timeOffset: CMTime) throws {
    let pixels = Int64(width) * Int64(height)
    let fpsInt = max(1, Int(fps.rounded()))
    let bitrate = max(AlhExportQuality.targetBitrate(pixels: pixels, fps: fpsInt,
                                                     quality: quality),
                      bitrateFloor)
    // Large frames prefer HEVC: H.264 hardware encoders top out around
    // 4096 wide / 8.8 Mpx, while HEVC covers the approved upscale sizes.
    let preferHEVC = width > 3840 || height > 2160 || pixels > 8_294_400
    let attempts: [AVVideoCodecType] = preferHEVC ? [.hevc, .h264] : [.h264, .hevc]

    var lastError: Error?
    var built: (AVAssetWriter, AVAssetWriterInput, AVAssetWriterInputPixelBufferAdaptor,
                AVAssetWriterInput?, AVAssetReader?, AVAssetReaderTrackOutput?,
                String, String)?
    for codec in attempts {
      do {
        built = try AlhVideoWriter.build(url: url, width: width, height: height,
                                         bitrate: bitrate, codec: codec,
                                         asset: asset, keepAudio: keepAudio)
        break
      } catch {
        lastError = error
        try? FileManager.default.removeItem(at: url)
      }
    }
    guard let built else {
      throw AlhError.message("无法创建视频编码器：\(lastError?.localizedDescription ?? "未知错误")")
    }
    writer = built.0
    videoInput = built.1
    adaptor = built.2
    audioInput = built.3
    audioReader = built.4
    audioOutput = built.5
    codecName = built.6
    audioNote = built.7
    audioOffset = timeOffset
    AlhLog.shared.info("编码参数 \(width)×\(height) \(codecName) 码率 \(bitrate / 1_000_000) Mbps 导出质量 \(AlhExportQuality.name(quality)) \(audioNote)")
  }

  private static func build(url: URL, width: Int, height: Int, bitrate: Int,
                            codec: AVVideoCodecType, asset: AVURLAsset,
                            keepAudio: Bool) throws
    -> (AVAssetWriter, AVAssetWriterInput, AVAssetWriterInputPixelBufferAdaptor,
        AVAssetWriterInput?, AVAssetReader?, AVAssetReaderTrackOutput?, String, String) {
    let writer = try AVAssetWriter(outputURL: url, fileType: .mp4)
    var compression: [String: Any] = [AVVideoAverageBitRateKey: bitrate]
    if codec == .h264 {
      compression[AVVideoProfileLevelKey] = AVVideoProfileLevelH264HighAutoLevel
    }
    let videoSettings: [String: Any] = [
      AVVideoCodecKey: codec,
      AVVideoWidthKey: width,
      AVVideoHeightKey: height,
      AVVideoCompressionPropertiesKey: compression,
      AVVideoColorPropertiesKey: [
        AVVideoColorPrimariesKey: AVVideoColorPrimaries_ITU_R_709_2,
        AVVideoTransferFunctionKey: AVVideoTransferFunction_ITU_R_709_2,
        AVVideoYCbCrMatrixKey: AVVideoYCbCrMatrix_ITU_R_709_2,
      ],
    ]
    let videoInput = AVAssetWriterInput(mediaType: .video, outputSettings: videoSettings)
    videoInput.expectsMediaDataInRealTime = false
    let adaptor = AVAssetWriterInputPixelBufferAdaptor(
      assetWriterInput: videoInput,
      sourcePixelBufferAttributes: [
        kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA,
        kCVPixelBufferWidthKey as String: width,
        kCVPixelBufferHeightKey as String: height,
      ])
    guard writer.canAdd(videoInput) else {
      throw AlhError.message("编码器不支持这个尺寸")
    }
    writer.add(videoInput)

    var audioInput: AVAssetWriterInput?
    var audioReader: AVAssetReader?
    var audioOutput: AVAssetReaderTrackOutput?
    var audioNote = "无音轨"
    if keepAudio, let track = asset.tracks(withMediaType: .audio).first,
       !track.formatDescriptions.isEmpty {
      let format = track.formatDescriptions[0] as! CMFormatDescription
      let subtype = CMFormatDescriptionGetMediaSubType(format)
      let reader = try AVAssetReader(asset: asset)
      if subtype == kAudioFormatMPEG4AAC {
        // Passthrough: compressed AAC samples move across untouched.
        let output = AVAssetReaderTrackOutput(track: track, outputSettings: nil)
        output.alwaysCopiesSampleData = false
        let input = AVAssetWriterInput(mediaType: .audio, outputSettings: nil,
                                       sourceFormatHint: format)
        input.expectsMediaDataInRealTime = false
        guard reader.canAdd(output), writer.canAdd(input) else {
          throw AlhError.message("音轨直通初始化失败")
        }
        reader.add(output)
        writer.add(input)
        audioInput = input
        audioReader = reader
        audioOutput = output
        audioNote = "音轨 AAC 直通"
      } else {
        var rate = 44100
        var channels = 2
        if let asbd = CMAudioFormatDescriptionGetStreamBasicDescription(format) {
          if asbd.pointee.mSampleRate > 0 { rate = Int(asbd.pointee.mSampleRate.rounded()) }
          if asbd.pointee.mChannelsPerFrame > 0 {
            channels = Int(asbd.pointee.mChannelsPerFrame)
          }
        }
        let targetRate = min(rate, 48000)
        let targetChannels = alhClamp(channels, 1, 2)
        let output = AVAssetReaderTrackOutput(track: track, outputSettings: [
          AVFormatIDKey: kAudioFormatLinearPCM,
          AVSampleRateKey: targetRate,
          AVNumberOfChannelsKey: targetChannels,
        ])
        output.alwaysCopiesSampleData = false
        let input = AVAssetWriterInput(mediaType: .audio, outputSettings: [
          AVFormatIDKey: kAudioFormatMPEG4AAC,
          AVSampleRateKey: targetRate,
          AVNumberOfChannelsKey: targetChannels,
          AVEncoderBitRateKey: min(256_000, 128_000 * targetChannels),
        ])
        input.expectsMediaDataInRealTime = false
        guard reader.canAdd(output), writer.canAdd(input) else {
          throw AlhError.message("音轨转码初始化失败")
        }
        reader.add(output)
        writer.add(input)
        audioInput = input
        audioReader = reader
        audioOutput = output
        audioNote = "音轨转 AAC \(targetRate)Hz \(targetChannels)声道"
      }
    }

    guard writer.startWriting() else {
      throw AlhError.message(writer.error?.localizedDescription ?? "编码器启动失败")
    }
    writer.startSession(atSourceTime: .zero)
    if let audioReader, !audioReader.startReading() {
      throw AlhError.message("音轨读取启动失败")
    }
    return (writer, videoInput, adaptor, audioInput, audioReader, audioOutput,
            codec == .hevc ? "HEVC" : "H.264", audioNote)
  }

  /// Start the concurrent audio pump. It honours pause/cancel through the
  /// job control, so a paused job does not let audio race ahead.
  func startAudioPump(control: AlhJobControl) {
    guard let audioInput, let audioOutput, !audioStarted else {
      audioDone.signal()
      return
    }
    audioStarted = true
    let offset = audioOffset
    DispatchQueue.global(qos: .utility).async { [weak self] in
      defer { self?.audioDone.signal() }
      while true {
        if control.isCancelled { return }
        do { try control.waitIfPaused() } catch { return }
        guard let sample = audioOutput.copyNextSampleBuffer() else { return }
        var toAppend = sample
        let pts = CMSampleBufferGetPresentationTimeStamp(sample)
        if offset != .zero, pts.isNumeric {
          let shifted = CMTimeSubtract(pts, offset)
          let duration = CMSampleBufferGetDuration(sample)
          if shifted.seconds < 0 {
            if duration.isNumeric, CMTimeAdd(shifted, duration).seconds <= 0 {
              continue
            }
            if let retimed = AlhVideoWriter.retime(sample, to: .zero) {
              toAppend = retimed
            } else {
              continue
            }
          } else if let retimed = AlhVideoWriter.retime(sample, to: shifted) {
            toAppend = retimed
          }
        }
        while !audioInput.isReadyForMoreMediaData {
          if control.isCancelled { return }
          Thread.sleep(forTimeInterval: 0.003)
        }
        if !audioInput.append(toAppend) {
          self?.audioError = "音轨写入失败"
          return
        }
      }
    }
  }

  private static func retime(_ sample: CMSampleBuffer, to pts: CMTime) -> CMSampleBuffer? {
    var timing = CMSampleTimingInfo(
      duration: CMSampleBufferGetDuration(sample),
      presentationTimeStamp: pts,
      decodeTimeStamp: .invalid)
    var copy: CMSampleBuffer?
    let status = CMSampleBufferCreateCopyWithNewTiming(
      allocator: kCFAllocatorDefault, sampleBuffer: sample,
      sampleTimingEntryCount: 1, sampleTimingArray: &timing,
      sampleBufferOut: &copy)
    return status == noErr ? copy : nil
  }

  /// Append one RGBA frame at an explicit presentation time, waiting for
  /// encoder back-pressure and honouring pause/cancel between frames.
  func append(frame: AlhFrame, pts: CMTime, control: AlhJobControl) throws {
    try control.waitIfPaused()
    while !videoInput.isReadyForMoreMediaData {
      if control.isCancelled { throw AlhError.cancelled }
      if writer.status == .failed {
        throw AlhError.message("视频编码失败：\(writer.error?.localizedDescription ?? "未知错误")")
      }
      Thread.sleep(forTimeInterval: 0.003)
    }
    let buffer = try makePixelBuffer(frame: frame)
    if !adaptor.append(buffer, withPresentationTime: pts) {
      if control.isCancelled { throw AlhError.cancelled }
      throw AlhError.message("视频编码失败：\(writer.error?.localizedDescription ?? "未知错误")")
    }
    framesWritten += 1
  }

  private func makePixelBuffer(frame: AlhFrame) throws -> CVPixelBuffer {
    var buffer: CVPixelBuffer?
    if let pool = adaptor.pixelBufferPool {
      CVPixelBufferPoolCreatePixelBuffer(kCFAllocatorDefault, pool, &buffer)
    }
    if buffer == nil {
      let attrs: [String: Any] = [
        kCVPixelBufferIOSurfacePropertiesKey as String: [String: Any](),
      ]
      CVPixelBufferCreate(kCFAllocatorDefault, frame.width, frame.height,
                          kCVPixelFormatType_32BGRA, attrs as CFDictionary, &buffer)
    }
    guard let pixelBuffer = buffer else {
      throw AlhError.message("视频编码失败：内存不足")
    }
    CVPixelBufferLockBaseAddress(pixelBuffer, [])
    defer { CVPixelBufferUnlockBaseAddress(pixelBuffer, []) }
    guard let base = CVPixelBufferGetBaseAddress(pixelBuffer) else {
      throw AlhError.message("视频编码失败：内存不足")
    }
    let rowBytes = CVPixelBufferGetBytesPerRow(pixelBuffer)
    let destination = base.assumingMemoryBound(to: UInt8.self)
    frame.pixels.withUnsafeBufferPointer { src in
      guard let input = src.baseAddress else { return }
      for y in 0..<frame.height {
        let srcRow = input + y * frame.width * 4
        let dstRow = destination + y * rowBytes
        for x in 0..<frame.width {
          let s = x * 4
          dstRow[s] = srcRow[s + 2]
          dstRow[s + 1] = srcRow[s + 1]
          dstRow[s + 2] = srcRow[s]
          dstRow[s + 3] = 255
        }
      }
    }
    return pixelBuffer
  }

  /// Finish both tracks and finalise the MP4. Blocks the worker until the
  /// audio pump drains; pause still applies to the pump, cancel aborts.
  func finish(control: AlhJobControl) throws {
    videoInput.markAsFinished()
    while audioDone.wait(timeout: .now() + 0.1) == .timedOut {
      if control.isCancelled {
        cancel()
        throw AlhError.cancelled
      }
    }
    audioInput?.markAsFinished()
    let done = DispatchSemaphore(value: 0)
    writer.finishWriting { done.signal() }
    done.wait()
    if writer.status != .completed {
      throw AlhError.message("视频导出失败：\(writer.error?.localizedDescription ?? "未知错误")")
    }
    if let audioError {
      AlhLog.shared.warn("\(audioError)，成品可能没有声音")
    }
  }

  func cancel() {
    if let audioReader, audioReader.status == .reading {
      audioReader.cancelReading()
    }
    if writer.status == .writing {
      writer.cancelWriting()
    }
  }
}
