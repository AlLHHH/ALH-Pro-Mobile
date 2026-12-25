import Flutter
import UIKit

@main
@objc class AppDelegate: FlutterAppDelegate, FlutterImplicitEngineDelegate {
  override func application(
    _ application: UIApplication,
    didFinishLaunchingWithOptions launchOptions: [UIApplication.LaunchOptionsKey: Any]?
  ) -> Bool {
    return super.application(application, didFinishLaunchingWithOptions: launchOptions)
  }

  func didInitializeImplicitFlutterEngine(_ engineBridge: FlutterImplicitEngineBridge) {
    GeneratedPluginRegistrant.register(with: engineBridge.pluginRegistry)
    // Register on the application registrar's messenger directly: it is
    // non-optional, unlike registrar(forPlugin:) which can return nil and
    // would silently leave the alh/mobile channel unregistered (Dart init
    // then never completes and the UI stays on the blank launch page).
    AlhChannel.register(messenger: engineBridge.applicationRegistrar.messenger())
  }
}
