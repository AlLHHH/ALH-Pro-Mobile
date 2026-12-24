import AVFoundation
import CoreMedia
import Foundation
import UIKit
import UserNotifications

// Job state machine for the three processing pages. One job at a time on a
// serial background queue, mirroring FlutterEndpoint + MediaBatch upstream:
// start is rejected while busy, pause is a real gate checked between
// frames/images (the C cancel flag is only for cancel), approval for an
// adjusted video-upscale size blocks the worker with a 3-minute timeout,
// per-file failures do not abort a batch, and finished files are saved to
// the gallery as one batch at the end.

/// Pause/cancel/approval gate shared by the worker, the audio pump and the
/// channel. The cancel flag lives at a stable address so it can be handed
/// to the native core, which polls it between tiles.
final class AlhJobControl {
  let cancelPointer: UnsafeMutablePointer<Int32>
  let progressPointer: UnsafeMutablePointer<Float>

  private let condition = NSCondition()
  private var cancelled = false
  private var paused = false
  private var pauseStartedAt: Date?
  private var pausedTotal: TimeInterval = 0
  private var approvalQuestion = ""
  private var approvalId: Int64 = 0
  private var approvalAnswer: Bool?
  private var approvalWaiting = false

  init() {
    cancelPointer = UnsafeMutablePointer<Int32>.allocate(capacity: 1)
    cancelPointer.initialize(to: 0)
    progressPointer = UnsafeMutablePointer<Float>.allocate(capacity: 1)
    progressPointer.initialize(to: 0)
  }

  deinit {
    cancelPointer.deinitialize(count: 1)
    cancelPointer.deallocate()
    progressPointer.deinitialize(count: 1)
    progressPointer.deallocate()
  }

  var isCancelled: Bool {
    condition.lock()
    defer { condition.unlock() }
    return cancelled
  }

  var isPaused: Bool {
    condition.lock()
    defer { condition.unlock() }
    return paused
  }

  var isApprovalWaiting: Bool {
    condition.lock()
    defer { condition.unlock() }
    return approvalWaiting
  }

  var pendingQuestion: String {
    condition.lock()
    defer { condition.unlock() }
    return approvalWaiting && !cancelled ? approvalQuestion : ""
  }

  var pendingApprovalId: Int64 {
    condition.lock()
    defer { condition.unlock() }
    return approvalId
  }

  /// Seconds spent paused so far, for the average-speed calculation.
  var pausedSeconds: TimeInterval {
    condition.lock()
    defer { condition.unlock() }
    if let pauseStartedAt {
      return pausedTotal + Date().timeIntervalSince(pauseStartedAt)
    }
    return pausedTotal
  }

  func setPaused(_ value: Bool) {
    condition.lock()
    if paused != value && !cancelled {
      paused = value
      if value {
        pauseStartedAt = Date()
      } else if let pauseStartedAt {
        pausedTotal += Date().timeIntervalSince(pauseStartedAt)
        self.pauseStartedAt = nil
      }
      condition.broadcast()
    }
    condition.unlock()
  }

  func cancel() {
    condition.lock()
    cancelled = true
    paused = false
    cancelPointer.pointee = 1
    condition.broadcast()
    condition.unlock()
  }

  /// Block while paused; throws when cancelled. Checked between frames and
  /// images and inside writer back-pressure waits, so pause takes effect at
  /// the next frame boundary even if a native call is in flight.
  func waitIfPaused() throws {
    condition.lock()
    while paused && !cancelled {
      condition.wait()
    }
    let wasCancelled = cancelled
    condition.unlock()
    if wasCancelled { throw AlhError.cancelled }
  }

  func checkCancelled() throws {
    if isCancelled { throw AlhError.cancelled }
  }

  /// Block until the user answers the size-confirmation prompt, the job is
  /// cancelled, or the timeout expires (upstream: 3 minutes, then the job
  /// fails with a timeout message; declining stops the job).
  func requestApproval(id: Int64, question: String,
                       timeout: TimeInterval = 180) throws -> Bool {
    condition.lock()
    approvalId = id
    approvalQuestion = question
    approvalAnswer = nil
    approvalWaiting = true
    let deadline = Date().addingTimeInterval(timeout)
    var result: Bool?
    var timedOut = false
    while approvalAnswer == nil && !cancelled {
      if !condition.wait(until: deadline) {
        timedOut = approvalAnswer == nil && !cancelled
        break
      }
    }
    result = approvalAnswer
    approvalWaiting = false
    approvalQuestion = ""
    approvalAnswer = nil
    let wasCancelled = cancelled
    condition.unlock()
    if wasCancelled { throw AlhError.cancelled }
    if timedOut {
      throw AlhError.message("超分尺寸确认已超时，请重新开始处理。")
    }
    return result ?? false
  }

  /// Returns false for a stale id (already answered, timed out or stopped),
  /// matching the upstream answer contract.
  func answer(id: Int64, accepted: Bool) -> Bool {
    condition.lock()
    defer { condition.unlock() }
    guard approvalWaiting, !cancelled, id == approvalId, approvalAnswer == nil else {
      return false
    }
    approvalAnswer = accepted
    condition.broadcast()
    return true
  }
}

/// Output-rate / average-speed text, same formats as JobMetrics upstream:
/// "输出 X fps" and "平均 Y 帧/秒" (paused time excluded).
struct AlhRateMeter {
  private var startedAt: Date?
  private var pausedAtStart: TimeInterval = 0
  private var outputFps: Double = 0

  mutating func begin(outputFps: Double, control: AlhJobControl) {
    startedAt = Date()
    pausedAtStart = control.pausedSeconds
    self.outputFps = outputFps
  }

  func text(framesWritten: Int, control: AlhJobControl) -> (rate: String, speed: String) {
    let rate = outputFps > 0 && outputFps.isFinite
      ? String(format: "输出 %@ fps", AlhRateMeter.trimmed(outputFps)) : ""
    guard let startedAt, framesWritten > 0 else { return (rate, "") }
    let elapsed = Date().timeIntervalSince(startedAt)
      - max(0, control.pausedSeconds - pausedAtStart)
    guard elapsed >= 1 else { return (rate, "") }
    let fps = Double(framesWritten) / elapsed
    let speed = fps < 0.01 ? "平均 <0.01 帧/秒"
      : String(format: "平均 %@ 帧/秒", AlhRateMeter.trimmed(fps))
    return (rate, speed)
  }

  private static func trimmed(_ value: Double) -> String {
    var text = String(format: "%.3f", value)
    while text.hasSuffix("0") { text.removeLast() }
    if text.hasSuffix(".") { text.removeLast() }
    return text
  }
}

final class AlhJobEngine {
  static let shared = AlhJobEngine()

  private let queue = DispatchQueue(label: "alh.job.worker", qos: .userInitiated)
  private let lock = NSLock()
  private var busy = false
  private var page = -1
  private var pct = 0
  private var message = ""
  private var lastMessage = ""
  private var outputRate = ""
  private var speed = ""
  private var control: AlhJobControl?
  private var logStart: Int64 = 0
  private var approvalCounter: Int64 = 0
  private var lastNotificationAt = Date.distantPast
  private var lastNotificationPct = -1
  private var backgroundTask: UIBackgroundTaskIdentifier = .invalid

  private init() {}

  var isBusy: Bool {
    lock.lock()
    defer { lock.unlock() }
    return busy
  }

  /// Directory holding copied inputs and finished outputs for the running
  /// job. Lives under Caches so cache size/clean accounting includes it.
  static func jobsDirectory() -> URL {
    let caches = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
    return caches.appendingPathComponent("alh-jobs", isDirectory: true)
  }

  // MARK: - Channel-facing API

  func start(spec: AlhSpec) throws -> [String: Any] {
    guard spec.page >= 0, spec.page <= 2, !spec.files.isEmpty else {
      throw AlhError.message("请选择文件")
    }
    lock.lock()
    if busy {
      lock.unlock()
      throw AlhError.message("请先结束当前任务")
    }
    let jobControl = AlhJobControl()
    busy = true
    page = spec.page
    pct = 0
    message = "准备中"
    lastMessage = ""
    outputRate = ""
    speed = ""
    control = jobControl
    logStart = AlhLog.shared.currentSequence()
    lock.unlock()

    AlhNative.applySettingsFromDefaults()
    AlhLog.shared.beginTask(page: spec.page)
    let titles = ["图片放大", "视频补帧", "视频超分"]
    AlhLog.shared.info("===== \(titles[spec.page])开始，共 \(spec.files.count) 个素材 =====")
    setIdleTimerForJob(running: true)
    beginBackgroundTask()
    requestNotificationAuthorization()
    notifyProgress(title: titles[spec.page], body: "准备中", pct: 0, force: true)

    queue.async { [weak self] in
      self?.run(spec: spec, control: jobControl, title: titles[spec.page])
    }
    return status(includeHistory: false)
  }

  func setPaused(_ paused: Bool) -> [String: Any] {
    lock.lock()
    let active = control
    let running = busy
    lock.unlock()
    // Upstream ignores pause while a size confirmation is on screen.
    if running, let active, !active.isCancelled, !active.isApprovalWaiting {
      active.setPaused(paused)
      AlhLog.shared.info(paused ? "任务已暂停" : "任务已继续")
    }
    return status(includeHistory: false)
  }

  func cancel() {
    lock.lock()
    let active = control
    lock.unlock()
    active?.cancel()
  }

  func answer(id: Int64, accepted: Bool) -> Bool {
    lock.lock()
    let active = control
    let running = busy
    lock.unlock()
    guard running, let active else { return false }
    return active.answer(id: id, accepted: accepted)
  }

  func status(includeHistory: Bool) -> [String: Any] {
    lock.lock()
    let snapshot = (busy: busy, page: page, pct: pct, message: message,
                    last: lastMessage, rate: outputRate, speed: speed,
                    control: control, logStart: logStart)
    lock.unlock()
    let logsOn = UserDefaults.standard.object(forKey: "show_log_panel") == nil
      || UserDefaults.standard.bool(forKey: "show_log_panel")
    let rawMessage: String
    if snapshot.busy {
      rawMessage = snapshot.control?.isCancelled == true ? "正在停止…" : snapshot.message
    } else {
      rawMessage = snapshot.last
    }
    let safeMessage = AlhLog.filterText(rawMessage)
    let history: Any = logsOn && (includeHistory || !snapshot.busy)
      ? AlhLog.shared.history() : NSNull()
    return [
      "busy": snapshot.busy,
      "page": snapshot.page,
      "paused": snapshot.busy && (snapshot.control?.isPaused ?? false),
      "outputRate": snapshot.busy ? snapshot.rate : "",
      "speed": snapshot.busy ? snapshot.speed : "",
      "pending": snapshot.busy ? (snapshot.control?.pendingQuestion ?? "") : "",
      "approvalId": snapshot.control?.pendingApprovalId ?? 0,
      "pct": snapshot.pct,
      "message": safeMessage.isEmpty && !rawMessage.isEmpty
        ? "处理结束（详情见日志）" : safeMessage,
      "history": history,
      "log": snapshot.busy && snapshot.page >= 0 && logsOn
        ? AlhLog.shared.recent(5, since: snapshot.logStart) : "",
    ]
  }

  // MARK: - Progress reporting

  private func report(pct newPct: Int, message newMessage: String,
                      rate: String? = nil, speed newSpeed: String? = nil) {
    lock.lock()
    pct = alhClamp(newPct, 0, 100)
    if !newMessage.isEmpty { message = newMessage }
    if let rate { outputRate = rate }
    if let newSpeed { speed = newSpeed }
    let currentPct = pct
    let currentMessage = message
    let currentPage = page
    lock.unlock()
    let titles = ["图片放大", "视频补帧", "视频超分"]
    if currentPage >= 0 {
      notifyProgress(title: titles[currentPage],
                     body: "\(currentPct)% \(currentMessage)", pct: currentPct,
                     force: false)
    }
  }

  // MARK: - Batch driver (MediaBatch.cs)

  private func run(spec: AlhSpec, control: AlhJobControl, title: String) {
    let fm = FileManager.default
    let workDir = AlhJobEngine.jobsDirectory()
      .appendingPathComponent(UUID().uuidString, isDirectory: true)
    var finalMessage = "\(title)已停止"
    var succeeded = false
    do {
      try fm.createDirectory(at: workDir, withIntermediateDirectories: true)
      report(pct: 0, message: "\(title)准备中")
      let inputs = try copyInputs(spec: spec, workDir: workDir, control: control)
      let result: (outputs: [URL], failed: Int, stopped: Int)
      if spec.page == 0 {
        result = try runPhotoBatch(spec: spec, inputs: inputs, workDir: workDir,
                                   control: control)
      } else {
        result = try runVideoBatch(spec: spec, inputs: inputs, workDir: workDir,
                                   control: control)
      }
      try control.checkCancelled()
      var text = "完成 \(result.outputs.count) 个，失败 \(result.failed) 个，停止 \(result.stopped) 个"
      if !result.outputs.isEmpty {
        report(pct: 99, message: "正在保存到相册")
        let outcome = AlhGallery.saveBatch(urls: result.outputs, video: spec.page != 0) {
          [weak self] index, total in
          self?.report(pct: 99, message: "正在保存 \(index)/\(total) 到相册")
        }
        if outcome.savedToDocuments == 0 {
          text += "\n已保存到手机相册"
        } else {
          text += "\n其中 \(outcome.savedToDocuments) 个因相册权限/格式原因未能存入相册，已改存应用文稿目录，请在系统设置允许相册权限"
        }
      }
      report(pct: 100, message: "完成")
      finalMessage = text
      succeeded = result.failed == 0
    } catch AlhError.cancelled {
      finalMessage = "\(title)已停止"
      AlhLog.shared.info("\(title)已停止")
    } catch let error as AlhError {
      finalMessage = "\(title)失败  \(error.text)"
      AlhLog.shared.error("\(title)失败 \(error.text)")
    } catch {
      finalMessage = "\(title)失败  \(error.localizedDescription)"
      AlhLog.shared.error("\(title)失败 \(error.localizedDescription)")
    }

    try? fm.removeItem(at: workDir)
    AlhLog.shared.info("[批次] \(finalMessage.replacingOccurrences(of: "\n", with: " "))")
    AlhLog.shared.info("===== 任务结束 =====")
    AlhLog.shared.endTask()

    lock.lock()
    busy = false
    lastMessage = finalMessage
    message = finalMessage
    outputRate = ""
    speed = ""
    self.control = nil
    lock.unlock()

    setIdleTimerForJob(running: false)
    endBackgroundTask()
    // Settings changed mid-job were deferred; apply them now that native
    // sessions are idle again.
    AlhNative.applySettingsFromDefaults()
    notifyCompletion(title: title, body: finalMessage, succeeded: succeeded)
  }

  /// Copy picked files into the job directory (upstream copies content URIs
  /// the same way): security-scoped access may not survive a long job, and
  /// the copy gives pause/cancel a clean checkpoint per file.
  private func copyInputs(spec: AlhSpec, workDir: URL,
                          control: AlhJobControl) throws -> [URL] {
    var inputs: [URL] = []
    for (index, text) in spec.files.enumerated() {
      try control.waitIfPaused()
      report(pct: 0, message: "正在读取素材 \(index + 1)/\(spec.files.count)")
      let source: URL
      if let url = URL(string: text), url.isFileURL {
        source = url
      } else {
        source = URL(fileURLWithPath: text)
      }
      let scoped = source.startAccessingSecurityScopedResource()
      defer { if scoped { source.stopAccessingSecurityScopedResource() } }
      let ext = source.pathExtension.isEmpty
        ? (spec.page == 0 ? "img" : "mp4") : source.pathExtension
      let destination = workDir.appendingPathComponent("src_\(index).\(ext)")
      do {
        try copyFile(from: source, to: destination, control: control)
      } catch AlhError.cancelled {
        throw AlhError.cancelled
      } catch {
        throw AlhError.message("无法打开所选素材，请重新选择")
      }
      let size = (try? FileManager.default.attributesOfItem(atPath: destination.path)[.size]
        as? NSNumber)?.int64Value ?? 0
      if size == 0 { throw AlhError.message("所选素材为空，请重新选择") }
      inputs.append(destination)
    }
    return inputs
  }

  private func copyFile(from source: URL, to destination: URL,
                        control: AlhJobControl) throws {
    let input = try FileHandle(forReadingFrom: source)
    defer { try? input.close() }
    FileManager.default.createFile(atPath: destination.path, contents: nil)
    let output = try FileHandle(forWritingTo: destination)
    defer { try? output.close() }
    while true {
      try control.waitIfPaused()
      let chunk = input.readData(ofLength: 1 << 20)
      if chunk.isEmpty { break }
      output.write(chunk)
    }
  }

  // MARK: - Page 0: photo upscale

  private func runPhotoBatch(spec: AlhSpec, inputs: [URL], workDir: URL,
                             control: AlhJobControl) throws
    -> (outputs: [URL], failed: Int, stopped: Int) {
    var outputs: [URL] = []
    var failed = 0
    AlhLog.shared.info("图片放大 模型 \(spec.photoModel) 原生倍率 \(alhios_photo_model_native_scale(Int32(spec.photoModel)))x 目标 \(spec.upscaleScale)x 修复模式 \(spec.repair) 格式 \(spec.jpeg ? "JPEG" : "PNG")")
    for (index, input) in inputs.enumerated() {
      try control.waitIfPaused()
      let output = workDir.appendingPathComponent(
        "upx_\(index).\(spec.jpeg ? "jpg" : "png")")
      do {
        try processPhoto(spec: spec, input: input, output: output,
                         index: index, total: inputs.count, control: control)
        outputs.append(output)
      } catch AlhError.cancelled {
        throw AlhError.cancelled
      } catch let error as AlhError {
        AlhLog.shared.error("第 \(index + 1) 张图片失败 \(error.text)")
        if inputs.count == 1 { throw error }
        failed += 1
      }
    }
    return (outputs, failed, 0)
  }

  private func processPhoto(spec: AlhSpec, input: URL, output: URL,
                            index: Int, total: Int,
                            control: AlhJobControl) throws {
    func slice(_ fraction: Double, _ text: String) {
      let pct = min(98, Int((Double(index) + fraction) * 100 / Double(total)))
      report(pct: pct, message: "\(index + 1)/\(total)  \(text)")
    }
    slice(0.02, "正在解码")
    let source = try AlhImageIO.decode(url: input)
    // Upstream caps photo output at a 4096 long edge (MaxOutputSide).
    let maxSide = 4096
    let longEdge = max(source.width, source.height)
    let effective = min(Double(spec.upscaleScale),
                        Double(maxSide) / Double(max(1, longEdge)))
    let targetW = max(2, Int((Double(source.width) * effective).rounded()))
    let targetH = max(2, Int((Double(source.height) * effective).rounded()))
    AlhLog.shared.info("图片 \(index + 1)/\(total) \(source.width)×\(source.height) 输出 \(targetW)×\(targetH)")
    slice(0.05, "输出 \(targetW)×\(targetH)")

    var frame: AlhFrame
    if targetW <= source.width && targetH <= source.height {
      // Already at or beyond the output cap: enhance in place, no upscale.
      frame = try AlhNative.resize(frame: source, toWidth: targetW, height: targetH)
    } else {
      var working = source
      let factor = AlhNative.blurPrescaleFactor(frame: source, repairMode: spec.repair)
      if factor < 0.999 {
        let preW = max(2, Int((Double(source.width) * factor).rounded()))
        let preH = max(2, Int((Double(source.height) * factor).rounded()))
        AlhLog.shared.info("糊图修复预缩 \(source.width)×\(source.height) 到 \(preW)×\(preH)")
        working = try AlhNative.resize(frame: source, toWidth: preW, height: preH)
      }
      try control.waitIfPaused()
      frame = try AlhNative.upscale(kind: 0, model: spec.photoModel,
                                    scale: spec.upscaleScale, tileCap: 0,
                                    frame: working, control: control) {
        [weak self] fraction in
        let pct = min(98, Int((Double(index) + 0.05 + 0.85 * fraction)
          * 100 / Double(total)))
        self?.report(pct: pct, message: "\(index + 1)/\(total)  超分中")
      }
      if frame.width != targetW || frame.height != targetH {
        frame = try AlhNative.resize(frame: frame, toWidth: targetW, height: targetH)
      }
    }
    try control.waitIfPaused()
    slice(0.93, "后处理")
    AlhNative.postprocess(frame: &frame, spec: spec)
    slice(0.97, "正在编码")
    let data = try AlhImageIO.encode(frame: frame, jpeg: spec.jpeg)
    try data.write(to: output, options: .atomic)
    AlhLog.shared.info("图片 \(index + 1)/\(total) 完成 后端 \(AlhNative.backendActiveText())")
  }

  // MARK: - Pages 1/2: video batch + size approval

  private struct UpscalePlan {
    var requestedW: Int
    var requestedH: Int
    var fitW: Int
    var fitH: Int
    var note: String?
  }

  /// Encoder/memory geometry for video upscale, simplified from
  /// VideoUpscalePolicy.Plan: requested size is even-aligned, then shrunk
  /// along macroblock steps until it fits the encoder ceiling (4096 side,
  /// 3840×2160 pixels for the hardware path) and a memory budget derived
  /// from physical RAM. Any shrink needs the user's approval, exactly like
  /// upstream NeedsApproval.
  private func upscalePlan(info: AlhVideoInfo, scale: Int) throws -> UpscalePlan {
    let sw = info.displayWidth
    let sh = info.displayHeight
    if max(sw, sh) > 4096 {
      throw AlhError.message("原片为 \(sw)×\(sh)，视频超分支持长边不超过 4096 像素的原片。")
    }
    func even(_ value: Double) -> Int { max(2, Int((value / 2).rounded()) * 2) }
    let requestedW = even(Double(sw * scale))
    let requestedH = even(Double(sh * scale))
    let sourcePixels = Int64(sw) * Int64(sh)
    let budget = Int64(Double(ProcessInfo.processInfo.physicalMemory) * 0.55)
    func fits(_ w: Int, _ h: Int) -> Bool {
      if w > 4096 || h > 4096 { return false }
      let pixels = Int64(w) * Int64(h)
      if pixels > 8_294_400 { return false }
      // Peak allowance shape from upstream: fixed workspace plus per-pixel
      // source/output buffers.
      let peak = 272 * 1_048_576 + 12 * sourcePixels + 14 * pixels
      return peak <= budget
    }
    if fits(requestedW, requestedH) {
      return UpscalePlan(requestedW: requestedW, requestedH: requestedH,
                         fitW: requestedW, fitH: requestedH, note: nil)
    }
    let wide = sw >= sh
    let maxEdge = max(requestedW, requestedH)
    let minEdge = max(sw, sh)
    var edge = (maxEdge - 1) & ~15
    while edge > minEdge {
      let other = even(Double(edge) * Double(min(sw, sh)) / Double(minEdge))
      if other >= min(sw, sh) && other <= min(requestedW, requestedH) {
        let w = wide ? edge : other
        let h = wide ? other : edge
        if fits(w, h) {
          return planWithNote(sw: sw, sh: sh, requestedW: requestedW,
                              requestedH: requestedH, fitW: w, fitH: h)
        }
      }
      edge -= 16
    }
    let baseW = even(Double(sw))
    let baseH = even(Double(sh))
    if fits(baseW, baseH) || (baseW <= 4096 && baseH <= 4096) {
      return planWithNote(sw: sw, sh: sh, requestedW: requestedW,
                          requestedH: requestedH, fitW: baseW, fitH: baseH)
    }
    throw AlhError.message("本机视频编码器无法按原片 \(sw)×\(sh) 或更大尺寸导出，请使用更小的原片。")
  }

  private func planWithNote(sw: Int, sh: Int, requestedW: Int, requestedH: Int,
                            fitW: Int, fitH: Int) -> UpscalePlan {
    var note = "\(sw)×\(sh) 原片，目标 \(requestedW)×\(requestedH)，可输出 \(fitW)×\(fitH)"
    if fitW == sw && fitH == sh { note += "（仅增强，不放大）" }
    note += "。编码器或可用内存受限"
    return UpscalePlan(requestedW: requestedW, requestedH: requestedH,
                       fitW: fitW, fitH: fitH, note: note)
  }

  private func runVideoBatch(spec: AlhSpec, inputs: [URL], workDir: URL,
                             control: AlhJobControl) throws
    -> (outputs: [URL], failed: Int, stopped: Int) {
    // Probe everything first so one approval covers the whole batch.
    var infos: [AlhVideoInfo] = []
    var plans: [UpscalePlan?] = []
    var notes: [String] = []
    for (index, input) in inputs.enumerated() {
      try control.waitIfPaused()
      let (_, info) = try AlhVideoProbe.probe(url: input)
      infos.append(info)
      if spec.page == 2 {
        let plan = try upscalePlan(info: info, scale: spec.upscaleScale)
        plans.append(plan)
        if let note = plan.note {
          notes.append("第 \(index + 1) 项  \(note)")
        }
      } else {
        plans.append(nil)
      }
    }
    if !notes.isEmpty {
      try control.checkCancelled()
      lock.lock()
      approvalCounter += 1
      let id = approvalCounter
      lock.unlock()
      report(pct: 0, message: "等待确认超分尺寸")
      AlhLog.shared.warn("超分尺寸需要确认 \(notes.joined(separator: "；"))")
      let accepted = try control.requestApproval(
        id: id, question: notes.joined(separator: "\n"))
      if !accepted {
        AlhLog.shared.info("用户取消了超分尺寸确认")
        throw AlhError.cancelled
      }
      AlhLog.shared.info("用户已确认调整后的超分尺寸")
    }

    var outputs: [URL] = []
    var failed = 0
    var firstError: AlhError?
    for (index, input) in inputs.enumerated() {
      try control.waitIfPaused()
      let output = workDir.appendingPathComponent("vidout_\(index).mp4")
      do {
        if spec.page == 2, let plan = plans[index] {
          try processVideoUpscale(spec: spec, input: input, output: output,
                                  info: infos[index], plan: plan,
                                  index: index, total: inputs.count,
                                  control: control)
        } else {
          try processVideoInterp(spec: spec, input: input, output: output,
                                 info: infos[index],
                                 index: index, total: inputs.count,
                                 control: control)
        }
        outputs.append(output)
      } catch AlhError.cancelled {
        try? FileManager.default.removeItem(at: output)
        throw AlhError.cancelled
      } catch let error as AlhError {
        try? FileManager.default.removeItem(at: output)
        AlhLog.shared.error("第 \(index + 1) 个视频失败 \(error.text)")
        if firstError == nil { firstError = error }
        failed += 1
      }
    }
    if outputs.isEmpty, let firstError {
      throw firstError
    }
    return (outputs, failed, 0)
  }

  private func videoSlice(index: Int, total: Int, fraction: Double) -> Int {
    min(98, Int((Double(index) + min(1, max(0, fraction))) * 100 / Double(total)))
  }

  // MARK: - Page 2: video upscale

  private func processVideoUpscale(spec: AlhSpec, input: URL, output: URL,
                                   info: AlhVideoInfo, plan: UpscalePlan,
                                   index: Int, total: Int,
                                   control: AlhJobControl) throws {
    AlhLog.shared.info("视频超分 \(index + 1)/\(total) \(info.displayWidth)×\(info.displayHeight) 到 \(plan.fitW)×\(plan.fitH) 模型 \(spec.upscaleModel) 倍率 \(spec.upscaleScale)x 分块 \(spec.upscaleTileSize) 导出质量 \(AlhExportQuality.name(spec.exportQuality))")
    let (asset, _) = try AlhVideoProbe.probe(url: input)
    let reader = try AlhVideoReader(asset: asset, rotation: info.rotation)
    let writer = try AlhVideoWriter(
      url: output, width: plan.fitW, height: plan.fitH, fps: info.fps,
      quality: spec.exportQuality, bitrateFloor: 0, asset: asset,
      keepAudio: spec.keepAudio, timeOffset: reader.timeOffset)
    writer.startAudioPump(control: control)
    var meter = AlhRateMeter()
    meter.begin(outputFps: info.fps, control: control)
    do {
      while let (frame, pts) = try reader.nextFrame() {
        try control.waitIfPaused()
        var upscaled = try AlhNative.upscale(
          kind: 1, model: spec.upscaleModel == 3 ? 5 : spec.upscaleModel, scale: spec.upscaleScale,
          tileCap: spec.upscaleTileSize, frame: frame, control: control)
        if upscaled.width != plan.fitW || upscaled.height != plan.fitH {
          upscaled = try AlhNative.resize(frame: upscaled, toWidth: plan.fitW,
                                          height: plan.fitH)
        }
        try writer.append(frame: upscaled, pts: pts, control: control)
        let fraction = info.durationSeconds > 0
          ? pts.seconds / info.durationSeconds
          : Double(reader.framesRead) / Double(max(1, info.estimatedFrames))
        let text = meter.text(framesWritten: writer.framesWritten, control: control)
        report(pct: videoSlice(index: index, total: total, fraction: fraction),
               message: "\(index + 1)/\(total)  超分中 第 \(reader.framesRead) 帧",
               rate: text.rate, speed: text.speed)
      }
      try control.checkCancelled()
      report(pct: videoSlice(index: index, total: total, fraction: 0.99),
             message: "\(index + 1)/\(total)  正在封装")
      try writer.finish(control: control)
    } catch {
      reader.cancel()
      writer.cancel()
      throw error
    }
    AlhLog.shared.info("视频超分 \(index + 1)/\(total) 完成 共 \(writer.framesWritten) 帧 后端 \(AlhNative.backendActiveText())")
  }

  // MARK: - Page 1: frame interpolation (RIFE / ALH Frame, dedup, scene cut)

  /// Timeline model: kept frames are anchors. Duplicates detected between
  /// two anchors are held, then the whole span is filled evenly at
  /// factor× the source cadence, so total duration and audio sync are
  /// preserved and interpolation phases land on the output grid. This is a
  /// streaming simplification of upstream StreamingDedup (which primes a
  /// statistical batch and can revise early decisions); decisions here are
  /// final once a frame is held, and duplicate comparison is against the
  /// last kept anchor rather than the previous raw frame.
  private func processVideoInterp(spec: AlhSpec, input: URL, output: URL,
                                  info: AlhVideoInfo,
                                  index: Int, total: Int,
                                  control: AlhJobControl) throws {
    let factor = spec.interpFactor
    let outW = info.displayWidth + (info.displayWidth % 2)
    let outH = info.displayHeight + (info.displayHeight % 2)
    let engineName = spec.interpEngine == 1 ? "ALH Frame 档位 \(spec.alhTier)"
      : "RIFE 模型 \(spec.rifeModel)"
    AlhLog.shared.info("视频补帧 \(index + 1)/\(total) \(info.displayWidth)×\(info.displayHeight) \(factor)x \(engineName) 去重 \(spec.dedup ? "开" : "关") 转场检测 \(spec.sceneCutEnabled ? "开" : "关") 导出质量 \(AlhExportQuality.name(spec.exportQuality))")
    let (asset, _) = try AlhVideoProbe.probe(url: input)
    let reader = try AlhVideoReader(asset: asset, rotation: info.rotation)
    let floor = AlhExportQuality.interpolationFloor(
      sourceBits: info.sourceBitrate, factor: factor, quality: spec.exportQuality)
    // The interp snapshot carries no KeepAudio field; upstream keeps the
    // audio track for interpolation jobs.
    let writer = try AlhVideoWriter(
      url: output, width: outW, height: outH, fps: info.fps * Double(factor),
      quality: spec.exportQuality, bitrateFloor: floor, asset: asset,
      keepAudio: true, timeOffset: reader.timeOffset)
    writer.startAudioPump(control: control)
    var meter = AlhRateMeter()
    meter.begin(outputFps: info.fps * Double(factor), control: control)
    let kernel = spec.interpEngine == 1 ? AlhFrameKernel(tier: spec.alhTier) : nil
    let interval = 1.0 / max(1, info.fps)
    var duplicates = 0
    var cuts = 0

    func emit(_ frame: AlhFrame, at pts: CMTime) throws {
      let ready = (frame.width == outW && frame.height == outH)
        ? frame : padEven(frame, width: outW, height: outH)
      try writer.append(frame: ready, pts: pts, control: control)
    }

    func interpolate(from a: AlhFrame, to b: AlhFrame,
                     phases: [Double]) throws -> [AlhFrame] {
      if let kernel {
        return try kernel.interpolate(from: a, to: b, phases: phases)
      }
      return try phases.map { phase in
        try AlhNative.rife(model: spec.rifeModel, quality: spec.rifeQuality,
                           halfResFlow: spec.rifeHalfResFlow, t: phase,
                           from: a, to: b, control: control)
      }
    }

    do {
      var anchor: (frame: AlhFrame, pts: CMTime)?
      var previousRaw: AlhFrame?
      var held = 0
      while let (frame, pts) = try reader.nextFrame() {
        try control.waitIfPaused()
        guard let currentAnchor = anchor, let prev = previousRaw else {
          try emit(frame, at: pts)
          anchor = (frame, pts)
          previousRaw = frame
          continue
        }

        var isCut = false
        var isDuplicate = false
        if spec.sceneCutEnabled || spec.dedup {
          if let stats = AlhNative.frameStats(prev: prev, cur: frame,
                                              sadThr: spec.dedupSadThr) {
            if spec.sceneCutEnabled
                && AlhNative.isSceneCut(stats: stats, sceneCut: spec.sceneCut) {
              isCut = true
            }
          }
          if spec.dedup && !isCut {
            // changed_frac convention (alh_dedup.cpp): mpdecimate
            // (level 2, algo 2) counts blocks above lo; the SSIM
            // engines count macro blocks above blockThr=4.
            let statsThr = (spec.dedupLevel == 2 && spec.dedupAlgo == 2)
              ? Double(spec.dedupLo) : 4.0
            if let stats = AlhNative.frameStats(prev: currentAnchor.frame, cur: frame,
                                                sadThr: statsThr) {
              let decision = AlhNative.dedupDecide(stats: stats, spec: spec)
              if decision == 1 {
                isDuplicate = true
              } else if decision == 2 && spec.sceneCutEnabled {
                isCut = true
              }
            }
          }
        }

        if isDuplicate {
          held += 1
          duplicates += 1
          previousRaw = frame
        } else {
          let span = pts.seconds - currentAnchor.pts.seconds
          if held == 0 && !isCut {
            // Ordinary pair: factor-1 intermediates at t = i/factor, with
            // presentation times interpolated on the source timeline (VFR).
            let phases = (1..<factor).map { Double($0) / Double(factor) }
            let frames = try interpolate(from: currentAnchor.frame, to: frame,
                                         phases: phases)
            for (offset, mid) in frames.enumerated() {
              let t = phases[offset]
              try emit(mid, at: CMTime(seconds: currentAnchor.pts.seconds + span * t,
                                       preferredTimescale: 600))
            }
          } else {
            // Held duplicates and/or a scene cut: fill the whole span on
            // the output grid. Across a cut, copy the nearer anchor instead
            // of blending two shots.
            if isCut { cuts += 1 }
            let intervals = held + 1
            let totalSlots = intervals * factor
            if totalSlots > 1 {
              let phases = (1..<totalSlots).map { Double($0) / Double(totalSlots) }
              let frames: [AlhFrame]
              if isCut {
                frames = phases.map { $0 < 0.5 ? currentAnchor.frame : frame }
              } else {
                frames = try interpolate(from: currentAnchor.frame, to: frame,
                                         phases: phases)
              }
              for (offset, mid) in frames.enumerated() {
                let t = phases[offset]
                try emit(mid, at: CMTime(seconds: currentAnchor.pts.seconds + span * t,
                                         preferredTimescale: 600))
              }
            }
          }
          try emit(frame, at: pts)
          anchor = (frame, pts)
          previousRaw = frame
          held = 0
        }

        let fraction = info.durationSeconds > 0
          ? pts.seconds / info.durationSeconds
          : Double(reader.framesRead) / Double(max(1, info.estimatedFrames))
        let text = meter.text(framesWritten: writer.framesWritten, control: control)
        report(pct: videoSlice(index: index, total: total, fraction: fraction),
               message: "\(index + 1)/\(total)  补帧中 第 \(reader.framesRead) 帧",
               rate: text.rate, speed: text.speed)
      }

      // Trailing duplicates: repeat the last anchor on the output grid so
      // the finished duration matches the source.
      if held > 0, let currentAnchor = anchor {
        for slot in 1...(held * factor) {
          try control.waitIfPaused()
          let pts = CMTime(seconds: currentAnchor.pts.seconds
            + interval * Double(slot) / Double(factor), preferredTimescale: 600)
          try emit(currentAnchor.frame, at: pts)
        }
      }
      try control.checkCancelled()
      report(pct: videoSlice(index: index, total: total, fraction: 0.99),
             message: "\(index + 1)/\(total)  正在封装")
      try writer.finish(control: control)
    } catch {
      reader.cancel()
      writer.cancel()
      throw error
    }
    AlhLog.shared.info("视频补帧 \(index + 1)/\(total) 完成 输出 \(writer.framesWritten) 帧 去重 \(duplicates) 帧 转场 \(cuts) 处")
  }

  private func padEven(_ frame: AlhFrame, width: Int, height: Int) -> AlhFrame {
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
        out.pixels[d + 3] = 255
      }
    }
    return out
  }

  // MARK: - Notifications, idle timer, background grace

  private func requestNotificationAuthorization() {
    UNUserNotificationCenter.current()
      .requestAuthorization(options: [.alert, .sound, .badge]) { _, _ in }
  }

  /// Progress notification, replaced in place and throttled (upstream
  /// JobThrottle/CompactNotification pace updates the same way). iOS has no
  /// foreground-service equivalent, so this plus a background-task grace
  /// period is the closest honest mapping; long jobs still need the app
  /// alive, which the completion notification covers when it finishes.
  private func notifyProgress(title: String, body: String, pct: Int, force: Bool) {
    lock.lock()
    let now = Date()
    let due = force || pct - lastNotificationPct >= 5
      || now.timeIntervalSince(lastNotificationAt) >= 5
    if due {
      lastNotificationAt = now
      lastNotificationPct = pct
    }
    lock.unlock()
    guard due else { return }
    let content = UNMutableNotificationContent()
    content.title = "\(title)处理中"
    content.body = AlhLog.filterText(body)
    content.sound = nil
    let request = UNNotificationRequest(identifier: "alh.job.progress",
                                        content: content, trigger: nil)
    UNUserNotificationCenter.current().add(request, withCompletionHandler: nil)
  }

  private func notifyCompletion(title: String, body: String, succeeded: Bool) {
    let center = UNUserNotificationCenter.current()
    center.removeDeliveredNotifications(withIdentifiers: ["alh.job.progress"])
    center.removePendingNotificationRequests(withIdentifiers: ["alh.job.progress"])
    let content = UNMutableNotificationContent()
    content.title = succeeded ? "\(title)完成" : "\(title)结束"
    let safe = AlhLog.filterText(body)
    content.body = safe.isEmpty ? "处理结束" : safe
    content.sound = .default
    let request = UNNotificationRequest(identifier: "alh.job.done",
                                        content: content, trigger: nil)
    center.add(request, withCompletionHandler: nil)
  }

  private func setIdleTimerForJob(running: Bool) {
    let keep = UserDefaults.standard.object(forKey: "keep_screen_on") == nil
      || UserDefaults.standard.bool(forKey: "keep_screen_on")
    DispatchQueue.main.async {
      UIApplication.shared.isIdleTimerDisabled = running && keep
    }
  }

  private func beginBackgroundTask() {
    DispatchQueue.main.async { [weak self] in
      guard let self else { return }
      self.backgroundTask = UIApplication.shared.beginBackgroundTask(
        withName: "alh.job") { [weak self] in
        self?.endBackgroundTask()
      }
    }
  }

  private func endBackgroundTask() {
    DispatchQueue.main.async { [weak self] in
      guard let self, self.backgroundTask != .invalid else { return }
      UIApplication.shared.endBackgroundTask(self.backgroundTask)
      self.backgroundTask = .invalid
    }
  }
}
