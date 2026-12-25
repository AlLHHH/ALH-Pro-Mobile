import AVFoundation
import Flutter
import Photos
import PhotosUI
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
final class AlhChannel: NSObject, UIDocumentPickerDelegate, PHPickerViewControllerDelegate {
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
      if let args = call.arguments as? [String: Any] {
        pick(images: (args["images"] as? Bool) ?? false,
             source: (args["source"] as? NSNumber)?.intValue ?? 0, result)
      } else {
        pick(images: (call.arguments as? Bool) ?? false, source: 0, result)
      }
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
      // Several methods reply with a bare string/bool (cache size, accept,
      // settings...). Without .fragmentsAllowed, JSONSerialization raises
      // an uncatchable NSException on a top-level fragment and kills the app.
      guard JSONSerialization.isValidJSONObject(value)
              || value is String || value is Bool || value is NSNumber else {
        result(FlutterError(code: "ios", message: "响应编码失败", details: nil))
        return
      }
      if let data = try? JSONSerialization.data(withJSONObject: value,
                                                 options: [.fragmentsAllowed]),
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
    case "visible":
      // Upstream toggles JobThrottle.Resumed; iOS has no equivalent
      // throttle gate, but the method must reply like upstream.
      reply(true)
    case "init":
      reply([
        "version": Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "1.1.0",
        "announcement": "", // iOS updates are independent of upstream Android releases
"showChanges": false,
        "agreement": defaults.string(forKey: "disclaimer_accepted") != "6",
        "qqGroup": "767832870",
        "terms": [
          ["一、请先备份原件", "请先备份重要文件，预留存储空间，长视频建议先试一小段。应用会另存结果。确认画面、声音和时长正常后，再决定是否删除原件。\n\n软件缺陷、设备兼容性问题、存储不足或系统结束后台任务，都可能导致处理失败、文件损坏或数据丢失。任务中断后，未保存的进度可能无法恢复。", true],
          ["二、设备负荷与后台运行", "超分和补帧会持续使用处理器、内存和存储空间，可能增加耗电和发热，引起卡顿或降频。「全速」会关闭应用自身的温控调速，系统仍可限制性能。设备异常发热或出现温度警告时，请停止处理并按系统提示操作。\n\n后台运行和通知权限可按需开启。即使已开启，系统仍可能中断任务。", false],
          ["三、处理结果的局限", "超分和修复可能生成原片中不存在的细节。补帧、去重和转码可能产生重影、漏帧、色差、压缩损失或音画偏差。请保留原件，不要仅凭处理结果判断真实细节或作出重要决定。", false],
          ["四、素材与他人权益", "请仅处理有权使用的图片、视频和音频，尊重著作权、肖像权及个人隐私。不得利用本软件伪造证据、冒充他人或传播违法内容。", false],
          ["五、导出免责声明", "导出不代表获得素材授权。发布或商用前，请确认已取得所需许可。", false],
          ["六、本地处理与日志隐私", "你选择的素材在设备上处理，处理过程不向开发者上传素材。临时文件可在任务结束后通过「清理缓存」清理。保存到相册的成品可能被设备上的同步服务备份。\n\n诊断日志在本机记录处理参数、系统环境、耗时和错误类型，自动过滤可识别的文件名、路径和敏感字段。日志过大时会移除较早的记录。关闭「显示运行日志」只隐藏界面显示。仅在你主动分享或导出时，才会将过滤后的副本交给你选择的应用或存储位置。", false],
          ["七、联网与第三方服务", "本地处理无需联网。启用自动检查后，应用在启动时和前台使用期间每两小时检查一次版本。自动或手动检查时，应用会连接 GitHub 查询版本，对方可接收 IP 地址等网络请求信息。可在设置中开启「不再提示更新」关闭自动检查。\n\n下载由浏览器完成。选择镜像会访问第三方 gh-proxy.com，请对照官方发布页核对安装包。访问官网、赞赏平台或分享文件时，相关服务按各自的条款处理信息。赞赏完全自愿。", false],
          ["八、开源许可与品牌", "软件源码采用 GNU GPL 第 3 版（GPL-3.0），允许商业使用。分发原版或修改版时，请按许可证保留声明并履行相应的源码提供义务。仅在本地修改和使用，无需向公众发布源码。\n\n开源许可不授予冒用官方名称、图标或赞赏码的权利。第三方组件与模型各自适用相应许可。许可原文及第三方声明见 github.com/AlLHHH/ALH-Pro-Mobile。", false],
          ["九、责任限制与用户权利", "本软件按现状提供，无法保证在所有设备上持续运行、处理成功或满足特定用途。因使用或无法使用本软件发生损失时，责任依适用法律确定。开发者仅在法律允许的范围内限制责任。\n\n本声明不排除或限制依法不得免除或限制的责任，包括造成人身损害，或因故意、重大过失造成财产损失的责任。你依法享有的权利不受影响。", true],
          ["十、查阅、更新与反馈", "可在「设置」中重新查阅本协议。重要条款变更后，应用会再次提示你阅读并确认。如有疑问或需要解释，请通过官方Q群 767832870 联系开发者。", false],
        ],
        // ALH Frame ships as the portable kernel behind Native/alh_api.h.
        "alh": true,
        // Upstream CanRunAlhPro: RAM >= 6000 MB (big-core check has no iOS
        // equivalent, so physical memory decides).
        "pro": ProcessInfo.processInfo.physicalMemory >= 6_000_000_000,
        "prefs": readSettings(),
        "extra": validatedExtra(),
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
        if let data = try? JSONSerialization.data(withJSONObject: options, options: [.fragmentsAllowed]),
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
      DispatchQueue.global(qos: .utility).async { [weak self] in
        let text = self?.cacheSizeText() ?? "0 KB"
        DispatchQueue.main.async { reply(text) }
      }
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
      // Only backend/gear touch native sessions. Selector changes
      // (scale/export/extra...) must not poke C++ on every tap.
      if !AlhJobEngine.shared.isBusy,
         payload["backend"] != nil || payload["gear"] != nil {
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
      "theme": max(0, min(2, intValue("theme_mode", 0))),
      "keep": boolValue("keep_screen_on", true),
      "logs": boolValue("show_log_panel", true),
      "backend": max(0, min(2, intValue("inference_backend", 0))),
      "gear": max(1, min(3, intValue("perf_gear", 2))),
      "photoModel": max(0, min(5, intValue("upscale_model", 0))),
      "videoModel": { let v = intValue("video_model", 1); return v == 4 ? 3 : max(0, min(3, v)) }(),
      "repair": max(0, min(5, intValue("blur_repair_mode", 0))),
      "engine": alhClamp(intValue("interp_engine", 0), 0, 1),
      "tier": max(0, min(2, intValue("alh_tier", 1))),
      "rife": max(0, min(1, intValue("interp_model", 0))),
      "quality": max(0, min(2, intValue("rife_quality_index", 0))),
    ]
  }

  private func writeSettings(_ payload: [String: Any]) {
    let intKeys: [String: (String, Int)] = [
      "theme": ("theme_mode", 2),
      "backend": ("inference_backend", 2),
      "photoModel": ("upscale_model", 5),
      "videoModel": ("video_model", 3),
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
        // Only a JSON object may be stored; anything else would break
        // Dart readOptions on next launch.
        if value is [String: Any],
           let data = try? JSONSerialization.data(withJSONObject: value, options: [.fragmentsAllowed]),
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

  private func validatedExtra() -> String {
    guard let saved = defaults.string(forKey: "flutter_options_v1"),
          let data = saved.data(using: .utf8),
          let object = try? JSONSerialization.jsonObject(with: data),
          object is [String: Any] else { return "{}" }
    return saved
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
    let releases = "https://github.com/yydxin/ALH-Pro-Mobile/releases"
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

  // User asked for the Photos library directly (not Files): image page
  // picks images, video pages pick videos, multi-select, copied to temp.
  private func pick(images: Bool, source: Int, _ result: @escaping FlutterResult) {
    guard pickResult == nil else {
      result(FlutterError(code: "busy", message: "请先完成上一次选择", details: nil))
      return
    }
    if source == 1 {
      // 文件管理: document picker, multi-select, copy into app sandbox.
      let types: [UTType] = images ? [.image] : [.movie, .video]
      let picker = UIDocumentPickerViewController(forOpeningContentTypes: types, asCopy: true)
      picker.allowsMultipleSelection = true
      picker.delegate = self
      pickResult = result
      topViewController()?.present(picker, animated: true)
      return
    }
    var config = PHPickerConfiguration(photoLibrary: .shared())
    config.selectionLimit = 0
    config.filter = images ? .images : .videos
    config.preferredAssetRepresentationMode = .current
    let picker = PHPickerViewController(configuration: config)
    picker.delegate = self
    pickResult = result
    topViewController()?.present(picker, animated: true)
  }

  func picker(_ picker: PHPickerViewController, didFinishPicking results: [PHPickerResult]) {
    picker.dismiss(animated: true)
    guard let pickResult else { return }
    self.pickResult = nil
    if results.isEmpty { pickResult(nil); return }
    let group = DispatchGroup()
    let lock = NSLock()
    var items: [Int: [String: Any]] = [:]
    for (index, item) in results.enumerated() {
      let provider = item.itemProvider
      let typeID = provider.registeredTypeIdentifiers.first {
        UTType($0)?.conforms(to: .image) == true || UTType($0)?.conforms(to: .movie) == true
      } ?? provider.registeredTypeIdentifiers.first
      guard let typeID else { continue }
      group.enter()
      provider.loadFileRepresentation(forTypeIdentifier: typeID) { url, _ in
        defer { group.leave() }
        guard let url else { return }
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("alh-picked", isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let name = provider.suggestedName ?? url.lastPathComponent
        let ext = (name as NSString).pathExtension.isEmpty ? url.pathExtension : (name as NSString).pathExtension
        let base = ((name as NSString).deletingPathExtension.isEmpty ? "media" : (name as NSString).deletingPathExtension)
        let dest = dir.appendingPathComponent("\(UUID().uuidString)-\(base).\(ext)")
        do {
          try FileManager.default.copyItem(at: url, to: dest)
          let size = (try? FileManager.default.attributesOfItem(atPath: dest.path)[.size] as? NSNumber)?.int64Value ?? 0
          lock.lock(); items[index] = ["uri": dest.absoluteString, "name": dest.lastPathComponent, "size": size]; lock.unlock()
        } catch { }
      }
    }
    group.notify(queue: .main) {
      pickResult(items.keys.sorted().compactMap { items[$0] })
    }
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
