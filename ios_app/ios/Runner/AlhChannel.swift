import AVFoundation
import Flutter
import Photos
import UIKit
import UniformTypeIdentifiers
import UserNotifications

// iOS implementation of the same `alh/mobile` channel the Android build
// exposes from FlutterHome.java + FlutterEndpoint.cs. The Dart UI is kept
// verbatim, so method names, argument shapes and JSON payloads must match
// the Android contract exactly.
//
// The processing job itself lives in AlhJobEngine.swift (state machine,
// approval, notifications) on top of AlhMedia.swift (AVFoundation IO and
// the shared native C ABI). This file only translates the channel contract.
final class AlhChannel: NSObject, UIDocumentPickerDelegate {
  static let shared = AlhChannel()

  private let defaults = UserDefaults.standard
  private var pickResult: FlutterResult?
  private var exportResult: FlutterResult?
  private var scopedURLs: [URL] = []

  private override init() { super.init() }

  static func register(messenger: FlutterBinaryMessenger) {
    let channel = FlutterMethodChannel(name: "alh/mobile", binaryMessenger: messenger)
    channel.setMethodCallHandler { call, result in
      shared.handle(call, result: result)
    }
  }

  // MARK: - routing

  private func handle(_ call: FlutterMethodCall, result: @escaping FlutterResult) {
    switch call.method {
    case "screen":
      UIApplication.shared.isIdleTimerDisabled = (call.arguments as? Bool) ?? false
      result(nil)
    case "backgroundStatus":
      backgroundStatus(result)
    case "openBattery", "openNotifications":
      // iOS has no battery-optimization exemption screen; both entries go
      // to the app's system settings page, the closest equivalent.
      openAppSettings(result)
    case "shareLog":
      shareLog(result)
    case "sponsor":
      openLink("https://www.ifdian.net/a/AlL666", result)
    case "github":
      openLink("https://github.com/AlLHHH/ALH-Pro-Mobile", result)
    case "website":
      openLink("https://alhpro.cn", result)
    case "openUpdate":
      let url = (call.arguments as? String) ?? ""
      if isReleaseURL(url) { openLink(url, result) }
      else { result(FlutterError(code: "update", message: "无效的更新链接", details: nil)) }
    case "thumbnail":
      thumbnail(call.arguments as? [String: Any] ?? [:], result)
    case "saveSponsor":
      saveSponsor(result)
    case "pick":
      pick(images: (call.arguments as? Bool) ?? false, result)
    case "permissions":
      requestPermissions(result)
    case "export":
      exportLog(result)
    default:
      // JSON engine methods (init/status/start/...): argument is a JSON
      // string, reply is a JSON string, mirroring Engine.call in Dart.
      engine(call.method, argument: call.arguments as? String, result: result)
    }
  }

  // MARK: - JSON engine contract (FlutterEndpoint.cs)

  private func engine(_ method: String, argument: String?, result: @escaping FlutterResult) {
    let payload: [String: Any] = {
      guard let argument, let data = argument.data(using: .utf8),
            let object = try? JSONSerialization.jsonObject(with: data),
            let dict = object as? [String: Any] else { return [:] }
      return dict
    }()

    func reply(_ value: Any) {
      if let data = try? JSONSerialization.data(withJSONObject: value),
         let text = String(data: data, encoding: .utf8) {
        result(text)
      } else {
        result(FlutterError(code: "ios", message: "响应编码失败", details: nil))
      }
    }
    func fail(_ message: String) {
      result(FlutterError(code: "ios", message: message, details: nil))
    }

    switch method {
    case "init":
      reply([
        "version": Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "1.1.0",
        "announcement": defaults.string(forKey: "flutter_release_announcement") ?? "",
        "showChanges": defaults.string(forKey: "flutter_release_notes_seen") !=
          (Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "1.1.0"),
        "agreement": defaults.string(forKey: "disclaimer_accepted") != "6",
        "qqGroup": "767832870",
        // ALH Frame ships as the portable kernel behind Native/alh_api.h.
        "alh": true,
        // Upstream CanRunAlhPro: RAM >= 6000 MB (big-core check has no iOS
        // equivalent, so physical memory decides).
        "pro": ProcessInfo.processInfo.physicalMemory >= 6_000_000_000,
        "prefs": readSettings(),
        "extra": defaults.string(forKey: "flutter_options_v1") ?? "{}",
        "status": AlhJobEngine.shared.status(includeHistory: true),
      ])
    case "cacheAnnouncement":
      let text = argument ?? ""
      if text.count > 64000 { reply(false); return }
      defaults.set(text, forKey: "flutter_release_announcement")
      reply(true)
    case "changesSeen":
      defaults.set(Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "1.1.0",
                   forKey: "flutter_release_notes_seen")
      reply(true)
    case "accept":
      if let mute = payload["muteUpdates"] as? Bool {
        var options: [String: Any] = [:]
        if let saved = defaults.string(forKey: "flutter_options_v1"),
           let data = saved.data(using: .utf8),
           let object = try? JSONSerialization.jsonObject(with: data),
           let dict = object as? [String: Any] { options = dict }
        options["muteUpdates"] = mute
        if let data = try? JSONSerialization.data(withJSONObject: options),
           let text = String(data: data, encoding: .utf8) {
          defaults.set(text, forKey: "flutter_options_v1")
        }
      }
      defaults.set("6", forKey: "disclaimer_accepted")
      reply(true)
    case "status":
      // Dart reloadLog passes `true` to ask for per-page history as well.
      reply(AlhJobEngine.shared.status(includeHistory: argument == "true"))
    case "logs":
      reply(AlhLog.shared.recent(100))
    case "cache":
      reply(cacheSizeText())
    case "clean":
      if AlhJobEngine.shared.isBusy {
        fail("请先结束当前任务")
      } else {
        cleanCache()
        reply(true)
      }
    case "cancel":
      AlhJobEngine.shared.cancel()
      reply(true)
    case "answer":
      let id = (payload["id"] as? NSNumber)?.int64Value ?? -1
      let accepted = (payload["accepted"] as? Bool)
        ?? (payload["accepted"] as? NSNumber)?.boolValue ?? false
      reply(AlhJobEngine.shared.answer(id: id, accepted: accepted))
    case "pause":
      // Argument is a bare JSON bool, not an object.
      let paused = argument == "true"
      reply(AlhJobEngine.shared.setPaused(paused))
    case "settings":
      writeSettings(payload)
      // Backend/gear setters reset native sessions, so mid-job changes are
      // persisted now and applied by the engine when the job ends
      // (FlutterEndpoint pending-settings semantics).
      if !AlhJobEngine.shared.isBusy {
        AlhNative.applySettingsFromDefaults()
      }
      reply(true)
    case "reset":
      if AlhJobEngine.shared.isBusy {
        fail("请先结束当前任务")
        return
      }
      resetSettings()
      if (payload["muteUpdates"] as? Bool) == true {
        defaults.set("{\"muteUpdates\":true}", forKey: "flutter_options_v1")
      } else {
        defaults.removeObject(forKey: "flutter_options_v1")
      }
      AlhNative.applySettingsFromDefaults()
      reply(readSettings())
    case "start":
      if defaults.string(forKey: "disclaimer_accepted") != "6" {
        fail("请先阅读使用协议")
      } else {
        do {
          reply(try AlhJobEngine.shared.start(spec: AlhSpec(payload: payload)))
        } catch let error as AlhError {
          fail(error.text)
        } catch {
          fail(error.localizedDescription)
        }
      }
    default:
      result(FlutterMethodNotImplemented)
    }
  }

  // Defaults mirror AppSettings.cs / FlutterEndpoint.ReadSettings.
  private func readSettings() -> [String: Any] {
    func intValue(_ key: String, _ fallback: Int) -> Int {
      defaults.object(forKey: key) == nil ? fallback : defaults.integer(forKey: key)
    }
    func boolValue(_ key: String, _ fallback: Bool) -> Bool {
      defaults.object(forKey: key) == nil ? fallback : defaults.bool(forKey: key)
    }
    return [
      "theme": intValue("theme_mode", 0),
      "keep": boolValue("keep_screen_on", true),
      "logs": boolValue("show_log_panel", true),
      "backend": intValue("inference_backend", 0),
      "gear": max(1, min(3, intValue("perf_gear", 2))),
      "photoModel": intValue("upscale_model", 0),
      "videoModel": intValue("video_model", 1),
      "repair": intValue("blur_repair_mode", 0),
      "engine": alhClamp(intValue("interp_engine", 0), 0, 1),
      "tier": max(0, min(2, intValue("alh_tier", 1))),
      "rife": intValue("interp_model", 0),
      "quality": intValue("rife_quality_index", 0),
    ]
  }

  private func writeSettings(_ payload: [String: Any]) {
    let intKeys: [String: (String, Int)] = [
      "theme": ("theme_mode", 2),
      "backend": ("inference_backend", 2),
      "photoModel": ("upscale_model", 4),
      "videoModel": ("video_model", 1),
      "repair": ("blur_repair_mode", 5),
      "tier": ("alh_tier", 2),
      "rife": ("interp_model", 1),
      "quality": ("rife_quality_index", 2),
    ]
    for (field, value) in payload {
      switch field {
      case "keep":
        if let v = value as? Bool { defaults.set(v, forKey: "keep_screen_on") }
      case "logs":
        if let v = value as? Bool { defaults.set(v, forKey: "show_log_panel") }
      case "gear":
        if let v = value as? NSNumber {
          defaults.set(max(1, min(3, v.intValue)), forKey: "perf_gear")
        }
      case "engine":
        if let v = value as? NSNumber {
          defaults.set(alhClamp(v.intValue, 0, 1), forKey: "interp_engine")
        }
      case "extra":
        if let data = try? JSONSerialization.data(withJSONObject: value),
           let text = String(data: data, encoding: .utf8) {
          defaults.set(text, forKey: "flutter_options_v1")
        }
      default:
        if let (key, limit) = intKeys[field], let v = value as? NSNumber {
          defaults.set(max(0, min(limit, v.intValue)), forKey: key)
        }
      }
    }
  }

  private func resetSettings() {
    for key in ["theme_mode", "keep_screen_on", "show_log_panel", "inference_backend",
                "perf_gear", "upscale_model", "video_model", "blur_repair_mode",
                "alh_tier", "interp_model", "rife_quality_index", "interp_engine"] {
      defaults.removeObject(forKey: key)
    }
  }

  // MARK: - system entries

  private func backgroundStatus(_ result: @escaping FlutterResult) {
    UNUserNotificationCenter.current().getNotificationSettings { settings in
      DispatchQueue.main.async {
        result([
          // No battery-optimization exemption exists on iOS; report the
          // low-power-mode state inverted as the closest signal.
          "battery": !ProcessInfo.processInfo.isLowPowerModeEnabled,
          "notifications": settings.authorizationStatus == .authorized ||
            settings.authorizationStatus == .provisional,
        ])
      }
    }
  }

  private func openAppSettings(_ result: @escaping FlutterResult) {
    guard let url = URL(string: UIApplication.openSettingsURLString) else {
      result(FlutterError(code: "settings", message: "打不开系统设置", details: nil))
      return
    }
    UIApplication.shared.open(url) { ok in result(ok) }
  }

  private func openLink(_ text: String, _ result: @escaping FlutterResult) {
    guard let url = URL(string: text) else {
      result(FlutterError(code: "browser", message: "无效的链接", details: nil))
      return
    }
    UIApplication.shared.open(url) { ok in
      if ok { result(true) }
      else {
        result(FlutterError(code: "browser",
                            message: "未找到可用的浏览器。你可以在浏览器中手动访问:\n\n\(text)",
                            details: nil))
      }
    }
  }

  private func isReleaseURL(_ url: String) -> Bool {
    let releases = "https://github.com/AlLHHH/ALH-Pro-Mobile/releases"
    if url == releases { return true }
    let pattern = "^\(NSRegularExpression.escapedPattern(for: releases))/tag/[vV]?[0-9]{1,9}(\\.[0-9]{1,9}){2}$"
    return url.range(of: pattern, options: .regularExpression) != nil
  }

  private func requestPermissions(_ result: @escaping FlutterResult) {
    UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound, .badge]) { _, _ in
      PHPhotoLibrary.requestAuthorization(for: .addOnly) { _ in
        DispatchQueue.main.async { result(true) }
      }
    }
  }

  // MARK: - picking / thumbnails

  private func topViewController() -> UIViewController? {
    UIApplication.shared.connectedScenes
      .compactMap { $0 as? UIWindowScene }
      .flatMap { $0.windows }
      .first { $0.isKeyWindow }?
      .rootViewController
  }

  private func pick(images: Bool, _ result: @escaping FlutterResult) {
    guard pickResult == nil else {
      result(FlutterError(code: "busy", message: "请先完成上一次选择", details: nil))
      return
    }
    let types: [UTType] = images ? [.image] : [.movie, .video]
    let picker = UIDocumentPickerViewController(forOpeningContentTypes: types, asCopy: false)
    picker.allowsMultipleSelection = true
    picker.delegate = self
    pickResult = result
    topViewController()?.present(picker, animated: true)
  }

  func documentPicker(_ controller: UIDocumentPickerViewController,
                      didPickDocumentsAt urls: [URL]) {
    if let exportResult {
      self.exportResult = nil
      // Export picker is presented with a prepared file; nothing to copy.
      exportResult(urls.first?.absoluteString)
      return
    }
    guard let pickResult else { return }
    self.pickResult = nil
    var items: [[String: Any]] = []
    for url in urls {
      if url.startAccessingSecurityScopedResource() { scopedURLs.append(url) }
      let size = (try? FileManager.default.attributesOfItem(atPath: url.path)[.size] as? NSNumber)?
        .int64Value ?? 0
      items.append(["uri": url.absoluteString, "name": url.lastPathComponent, "size": size])
    }
    pickResult(items)
  }

  func documentPickerWasCancelled(_ controller: UIDocumentPickerViewController) {
    pickResult?(nil)
    pickResult = nil
    exportResult?(nil)
    exportResult = nil
  }

  private func thumbnail(_ args: [String: Any], _ result: @escaping FlutterResult) {
    guard let text = args["uri"] as? String, let url = URL(string: text) else {
      result(nil)
      return
    }
    let photo = (args["photo"] as? Bool) ?? false
    DispatchQueue.global(qos: .utility).async {
      var image: UIImage?
      if photo {
        image = UIImage(contentsOfFile: url.path)
      } else {
        let asset = AVURLAsset(url: url)
        let generator = AVAssetImageGenerator(asset: asset)
        generator.appliesPreferredTrackTransform = true
        generator.maximumSize = CGSize(width: 160, height: 160)
        if let cg = try? generator.copyCGImage(at: .zero, actualTime: nil) {
          image = UIImage(cgImage: cg)
        }
      }
      var data: Data?
      if let image {
        let edge: CGFloat = 160
        let scale = min(1, edge / max(image.size.width, image.size.height))
        if scale < 1 {
          let size = CGSize(width: max(1, image.size.width * scale),
                            height: max(1, image.size.height * scale))
          let renderer = UIGraphicsImageRenderer(size: size)
          let resized = renderer.image { _ in image.draw(in: CGRect(origin: .zero, size: size)) }
          data = resized.jpegData(compressionQuality: 0.85)
        } else {
          data = image.jpegData(compressionQuality: 0.85)
        }
      }
      DispatchQueue.main.async {
        result(data.map { FlutterStandardTypedData(bytes: $0) })
      }
    }
  }

  // MARK: - log share / export, sponsor image, cache

  private func logFile() -> URL? {
    let text = AlhLog.shared.exportText()
    let formatter = DateFormatter()
    formatter.dateFormat = "yyyyMMdd-HHmmss"
    let url = FileManager.default.temporaryDirectory
      .appendingPathComponent("ALHPro-日志-\(formatter.string(from: Date())).txt")
    do {
      try text.write(to: url, atomically: true, encoding: .utf8)
      return url
    } catch {
      return nil
    }
  }

  private func shareLog(_ result: @escaping FlutterResult) {
    guard let url = logFile(), let top = topViewController() else {
      result(FlutterError(code: "share", message: "还没有日志文件", details: nil))
      return
    }
    let sheet = UIActivityViewController(activityItems: [url], applicationActivities: nil)
    sheet.popoverPresentationController?.sourceView = top.view
    top.present(sheet, animated: true) { result(true) }
  }

  private func exportLog(_ result: @escaping FlutterResult) {
    guard let url = logFile() else {
      result(FlutterError(code: "share", message: "还没有日志文件", details: nil))
      return
    }
    let picker = UIDocumentPickerViewController(forExporting: [url], asCopy: true)
    picker.delegate = self
    exportResult = result
    topViewController()?.present(picker, animated: true)
  }

  private func saveSponsor(_ result: @escaping FlutterResult) {
    // The sponsor image ships as a Flutter asset; resolve it in the bundle.
    let candidates = [
      Bundle.main.path(forResource: "zanshang", ofType: "jpg",
                       inDirectory: "Frameworks/App.framework/flutter_assets/assets"),
      Bundle.main.path(forResource: "zanshang", ofType: "jpg"),
    ]
    guard let path = candidates.compactMap({ $0 }).first,
          let image = UIImage(contentsOfFile: path) else {
      result(FlutterError(code: "save", message: "找不到赞赏码图片", details: nil))
      return
    }
    PHPhotoLibrary.requestAuthorization(for: .addOnly) { status in
      guard status == .authorized || status == .limited else {
        DispatchQueue.main.async {
          result(FlutterError(code: "save", message: "没有相册保存权限", details: nil))
        }
        return
      }
      PHPhotoLibrary.shared().performChanges {
        PHAssetChangeRequest.creationRequestForAsset(from: image)
      } completionHandler: { ok, error in
        DispatchQueue.main.async {
          if ok { result(true) }
          else {
            result(FlutterError(code: "save",
                                message: error?.localizedDescription ?? "保存失败",
                                details: nil))
          }
        }
      }
    }
  }

  private func cacheDirectory() -> URL {
    FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
  }

  private func cacheSizeText() -> String {
    var total: Int64 = 0
    // The job scratch directory (copied inputs + outputs) lives under
    // Caches/alh-jobs, so enumerating Caches already includes it; count it
    // explicitly as well in case the layout ever moves.
    var roots = [cacheDirectory()]
    let jobs = AlhJobEngine.jobsDirectory()
    if !jobs.path.hasPrefix(cacheDirectory().path) { roots.append(jobs) }
    for root in roots {
      if let enumerator = FileManager.default.enumerator(
        at: root, includingPropertiesForKeys: [.fileSizeKey]) {
        for case let url as URL in enumerator {
          total += Int64((try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0)
        }
      }
    }
    let formatter = ByteCountFormatter()
    formatter.countStyle = .file
    return formatter.string(fromByteCount: total)
  }

  private func cleanCache() {
    // Only called while no job is running (guarded in the engine switch),
    // so removing the whole job scratch directory is safe. Models live in
    // the bundle or Documents and are never touched here.
    let fm = FileManager.default
    if let items = try? fm.contentsOfDirectory(at: cacheDirectory(),
                                               includingPropertiesForKeys: nil) {
      for item in items { try? fm.removeItem(at: item) }
    }
    try? fm.removeItem(at: AlhJobEngine.jobsDirectory())
    AlhLog.shared.info("缓存已清理")
  }
}
