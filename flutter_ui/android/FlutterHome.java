package com.alhhh.alhpro;

import android.app.Activity;
import android.app.ActivityManager;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.os.*;
import android.content.*;
import android.database.Cursor;
import android.database.MatrixCursor;
import android.media.MediaScannerConnection;
import android.net.Uri;
import android.provider.MediaStore;
import android.provider.OpenableColumns;
import android.content.res.Configuration;
import android.hardware.display.DisplayManager;
import android.util.Log;
import android.view.Display;
import android.view.Window;
import android.view.WindowManager;
import android.content.pm.PackageManager;
import io.flutter.embedding.android.FlutterActivity;
import io.flutter.embedding.engine.FlutterEngine;
import io.flutter.embedding.engine.FlutterShellArgs;
import io.flutter.plugin.common.MethodChannel;
import java.io.*;
import java.text.SimpleDateFormat;
import java.util.concurrent.*;
import java.util.*;
import org.json.*;

public final class FlutterHome extends FlutterActivity {
    private static final String CHANNEL = "alh/mobile";
    private static final String REFRESH_TAG = "ALHRefresh";
    private static final Uri ENGINE_URI = Uri.parse("content://com.alhhh.alhpro.engine");
    private static final String NOTIFY_CHANNEL = "alh_pro_job";
    private static final String SPONSOR_URL = "https://www.ifdian.net/a/AlL666";
    private static final String GITHUB_URL = "https://github.com/AlLHHH/ALH-Pro-Mobile";
    private static final String WEBSITE_URL = "https://alhpro.cn";
    private static final int PICK = 4701, PERMISSION = 4702, EXPORT = 4703, SAVE_PERMISSION = 4704, NOTIFY_PERMISSION = 4705;
    private static final ExecutorService work = Executors.newSingleThreadExecutor();
    // Slow document providers must not hold up job status, cancellation or settings.
    private static final ExecutorService documents = Executors.newSingleThreadExecutor();
    private static final ExecutorService files = Executors.newSingleThreadExecutor();
    // A provider may ignore cancellation. Keep at most one lookup and no backlog.
    private static final ExecutorService metadata = new ThreadPoolExecutor(
        0, 1, 30L, TimeUnit.SECONDS, new SynchronousQueue<Runnable>());
    private static final ExecutorService lifecycle = Executors.newSingleThreadExecutor();
    private MethodChannel.Result pending, savePending, notifyPending;
    private MethodChannel bridge;
    private KyantDock kyantDock;
    private boolean images, logSharing;
    private Map<?, ?> pendingPicker;
    private boolean refreshActive, powerSaveReceiverRegistered, displayListenerRegistered;
    private BroadcastReceiver powerSaveReceiver;
    private DisplayManager displayManager;
    private DisplayManager.DisplayListener displayListener;
    private String lastRefreshLog;

    // The Dart safe-graphics flag arrives after engine creation. If Android
    // confirms a crash before Flutter displayed anything, retry this process
    // using the compatibility renderer. Normal stops and upgrades do not count.
    private boolean compatibilityRenderer;
    private SharedPreferences launchPrefs;
    private static final String LAUNCH_PID = "pendingFlutterPid";
    private static final String LAUNCH_TIME = "pendingFlutterTime";

    @android.annotation.TargetApi(30)
    private boolean failedBeforeFirstFrame(int pid, long started) {
        if (pid <= 0 || started <= 0 || pid == android.os.Process.myPid()) return false;
        ActivityManager manager = (ActivityManager) getSystemService(ACTIVITY_SERVICE);
        if (manager == null) return false;
        for (android.app.ApplicationExitInfo exit :
                manager.getHistoricalProcessExitReasons(getPackageName(), pid, 1)) {
            long elapsed = exit.getTimestamp() - started;
            int reason = exit.getReason();
            if (exit.getPid() == pid && getPackageName().equals(exit.getProcessName())
                    && elapsed >= 0 && elapsed <= 15000
                    && (reason == android.app.ApplicationExitInfo.REASON_CRASH_NATIVE
                        || reason == android.app.ApplicationExitInfo.REASON_CRASH)) return true;
        }
        return false;
    }

    @Override public FlutterShellArgs getFlutterShellArgs() {
        FlutterShellArgs args = super.getFlutterShellArgs();
        if (compatibilityRenderer) {
            args.remove(FlutterShellArgs.ARG_ENABLE_IMPELLER);
            args.add(FlutterShellArgs.ARG_DISABLE_IMPELLER);
            Log.w("ALHStartup", "First-frame crash recovery: compatibility renderer");
        }
        return args;
    }

    @Override public void onFlutterUiDisplayed() {
        super.onFlutterUiDisplayed();
        if (launchPrefs == null) return;
        try {
            launchPrefs.edit().remove(LAUNCH_PID).remove(LAUNCH_TIME).apply();
        } catch (RuntimeException ignored) { }
        launchPrefs = null;
    }

    @Override protected void onCreate(Bundle savedInstanceState) {
        if (Build.VERSION.SDK_INT >= 30) {
            try {
                launchPrefs = getSharedPreferences("alh_native", MODE_PRIVATE);
                compatibilityRenderer = failedBeforeFirstFrame(
                        launchPrefs.getInt(LAUNCH_PID, 0), launchPrefs.getLong(LAUNCH_TIME, 0));
                launchPrefs.edit().putInt(LAUNCH_PID, android.os.Process.myPid())
                        .putLong(LAUNCH_TIME, System.currentTimeMillis()).apply();
            } catch (RuntimeException | LinkageError error) {
                Log.w("ALHStartup", "Launch history unavailable", error);
            }
        }
        super.onCreate(savedInstanceState);
        // Android 12+ otherwise fades out the same mark that Flutter is about
        // to animate. Hand it off on the first drawn frame, without a timer.
        if (Build.VERSION.SDK_INT >= 31) {
            try { SplashHandoff.install(this); }
            catch (RuntimeException | LinkageError error) {
                Log.w("ALH", "Using system splash transition", error);
            }
        }
    }

    @android.annotation.TargetApi(31)
    private static final class SplashHandoff {
        static void install(Activity activity) {
            activity.getSplashScreen().setOnExitAnimationListener(
                new android.window.SplashScreen.OnExitAnimationListener() {
                    @Override public void onSplashScreenExit(android.window.SplashScreenView view) {
                        try { view.remove(); }
                        catch (RuntimeException | LinkageError error) {
                            Log.w("ALH", "Splash already detached", error);
                        }
                    }
                });
        }
    }

    private void reportVisibility(boolean value) {
        final ContentResolver resolver = getApplicationContext().getContentResolver();
        lifecycle.execute(new Runnable() { public void run() {
            try { resolver.call(ENGINE_URI, "visible", Boolean.toString(value), null); }
            catch (RuntimeException unavailable) { Log.w("ALH", "Engine visibility unavailable"); }
        }});
    }
    @Override protected void onResume() { super.onResume(); reportVisibility(true); startRefreshRate(); }
    @Override protected void onPause() { stopRefreshRate("pause"); reportVisibility(false); super.onPause(); }
    @Override public void onConfigurationChanged(Configuration newConfig) {
        super.onConfigurationChanged(newConfig);
        if (refreshActive) updateRefreshRate("config");
    }
    @Override protected void onDestroy() { stopRefreshRate("destroy"); super.onDestroy(); }

    private Display activeDisplay() {
        if (Build.VERSION.SDK_INT >= 30) {
            Display display = getDisplay();
            if (display != null) return display;
        }
        WindowManager manager = getWindowManager();
        return manager == null ? null : manager.getDefaultDisplay();
    }

    private void logRefresh(String message) {
        if (message.equals(lastRefreshLog)) return;
        lastRefreshLog = message;
        Log.i(REFRESH_TAG, message);
    }

    private void startRefreshRate() {
        if (!refreshActive) {
            refreshActive = true;
            registerRefreshListeners();
        }
        updateRefreshRate("resume");
    }

    private void registerRefreshListeners() {
        if (!powerSaveReceiverRegistered) {
            try {
                if (powerSaveReceiver == null) {
                    powerSaveReceiver = new BroadcastReceiver() {
                        @Override public void onReceive(Context context, Intent intent) {
                            if (refreshActive) updateRefreshRate("powerSave");
                        }
                    };
                }
                IntentFilter filter = new IntentFilter(PowerManager.ACTION_POWER_SAVE_MODE_CHANGED);
                if (Build.VERSION.SDK_INT >= 33) registerReceiver(powerSaveReceiver, filter, Context.RECEIVER_NOT_EXPORTED);
                else registerReceiver(powerSaveReceiver, filter);
                powerSaveReceiverRegistered = true;
            } catch (Exception e) {
                Log.w(REFRESH_TAG, "power listener failed: " + e);
            }
        }
        if (!displayListenerRegistered) {
            try {
                displayManager = (DisplayManager) getSystemService(DISPLAY_SERVICE);
                if (displayManager != null) {
                    if (displayListener == null) {
                        displayListener = new DisplayManager.DisplayListener() {
                            @Override public void onDisplayAdded(int displayId) { }
                            @Override public void onDisplayRemoved(int displayId) {
                                if (!refreshActive) return;
                                updateRefreshRate("displayRemoved");
                            }
                            @Override public void onDisplayChanged(int displayId) {
                                if (!refreshActive) return;
                                updateRefreshRate("display");
                            }
                        };
                    }
                    displayManager.registerDisplayListener(displayListener, new Handler(Looper.getMainLooper()));
                    displayListenerRegistered = true;
                }
            } catch (Exception e) {
                Log.w(REFRESH_TAG, "display listener failed: " + e);
            }
        }
    }

    private void stopRefreshRate(String reason) {
        refreshActive = false;
        if (powerSaveReceiverRegistered && powerSaveReceiver != null) {
            try { unregisterReceiver(powerSaveReceiver); } catch (Exception ignored) { }
        }
        powerSaveReceiverRegistered = false;
        if (displayListenerRegistered && displayManager != null && displayListener != null) {
            try { displayManager.unregisterDisplayListener(displayListener); } catch (Exception ignored) { }
        }
        displayListenerRegistered = false;
        clearRefreshRate(reason);
    }

    private void updateRefreshRate(String reason) {
        if (!refreshActive) return;
        try {
            Display display = activeDisplay();
            if (display == null || !display.isValid()) {
                clearRefreshRate("no-display");
                return;
            }
            PowerManager power = (PowerManager) getSystemService(POWER_SERVICE);
            if (power != null && power.isPowerSaveMode()) {
                if (!clearRefreshRate("power-save")) logRefresh("hold reason=power-save display=" + display.getDisplayId());
                return;
            }
            Display.Mode current = display.getMode();
            Display.Mode[] modes = display.getSupportedModes();
            if (current == null || modes == null || modes.length == 0) {
                clearRefreshRate("no-modes");
                return;
            }
            int width = current.getPhysicalWidth();
            int height = current.getPhysicalHeight();
            Display.Mode best = null;
            TreeSet<Float> rates = new TreeSet<Float>();
            for (int i = 0; i < modes.length; i++) {
                Display.Mode mode = modes[i];
                if (mode == null) continue;
                if (mode.getPhysicalWidth() != width || mode.getPhysicalHeight() != height) continue;
                float rate = mode.getRefreshRate();
                if (!(rate > 0f)) continue;
                rates.add(Float.valueOf(rate));
                if (best == null) {
                    best = mode;
                } else if (rate > best.getRefreshRate() + 0.01f) {
                    best = mode;
                } else if (Math.abs(rate - best.getRefreshRate()) <= 0.01f && mode.getModeId() == current.getModeId()) {
                    best = mode;
                }
            }
            if (best == null) {
                clearRefreshRate("no-same-res");
                return;
            }
            boolean rateOnly = Build.VERSION.SDK_INT >= 34 || best.getModeId() <= 0;
            int wantMode = rateOnly ? 0 : best.getModeId();
            float wantRate = rateOnly ? best.getRefreshRate() : 0f;
            Window window = getWindow();
            if (window == null) return;
            WindowManager.LayoutParams params = window.getAttributes();
            if (params.preferredDisplayModeId == wantMode && Float.compare(params.preferredRefreshRate, wantRate) == 0) return;
            params.preferredDisplayModeId = wantMode;
            params.preferredRefreshRate = wantRate;
            window.setAttributes(params);
            String seamless = Build.VERSION.SDK_INT >= 31 ? (isSeamless(current, best.getRefreshRate()) ? "yes" : "no") : "n/a";
            String request = rateOnly ? "preferredRefreshRate=" + wantRate : "preferredDisplayModeId=" + wantMode;
            logRefresh(String.format(Locale.US,
                "apply reason=%s display=%d current=%d:%dx%d@%.1f rates=%s api=%d %s mode=%d:%dx%d@%.1f seamless=%s",
                reason, display.getDisplayId(), current.getModeId(), width, height, current.getRefreshRate(),
                rates, Build.VERSION.SDK_INT, request, best.getModeId(),
                best.getPhysicalWidth(), best.getPhysicalHeight(), best.getRefreshRate(), seamless));
        } catch (Exception e) {
            Log.w(REFRESH_TAG, "update failed: " + e);
        }
    }

    private boolean clearRefreshRate(String reason) {
        try {
            Window window = getWindow();
            if (window == null) return false;
            WindowManager.LayoutParams params = window.getAttributes();
            if (params.preferredDisplayModeId == 0 && Float.compare(params.preferredRefreshRate, 0f) == 0) return false;
            params.preferredDisplayModeId = 0;
            params.preferredRefreshRate = 0f;
            window.setAttributes(params);
            logRefresh("clear reason=" + reason);
            return true;
        } catch (Exception e) {
            Log.w(REFRESH_TAG, "clear failed: " + e);
            return false;
        }
    }

    private static boolean isSeamless(Display.Mode current, float targetRate) {
        if (Build.VERSION.SDK_INT < 31) return false;
        try {
            if (Math.abs(current.getRefreshRate() - targetRate) <= 0.01f) return true;
            float[] alternatives = current.getAlternativeRefreshRates();
            if (alternatives != null) {
                for (int i = 0; i < alternatives.length; i++) {
                    if (Math.abs(alternatives[i] - targetRate) <= 0.01f) return true;
                }
            }
        } catch (Exception ignored) { }
        return false;
    }

    @Override public void configureFlutterEngine(FlutterEngine engine) {
        if (Build.VERSION.SDK_INT >= 33) {
            try {
                ActivityManager manager = (ActivityManager) getSystemService(ACTIVITY_SERVICE);
                if (manager == null || !manager.isLowRamDevice()) kyantDock = new KyantDock(engine);
            } catch (RuntimeException | LinkageError | OutOfMemoryError error) {
                Log.w("ALH", "Using Flutter dock", error);
            }
        }
        bridge = new MethodChannel(engine.getDartExecutor().getBinaryMessenger(), CHANNEL);
        bridge.setMethodCallHandler(new MethodChannel.MethodCallHandler(){ public void onMethodCall(io.flutter.plugin.common.MethodCall call, MethodChannel.Result reply) {
            try {
                switch (call.method) {
                    case "screen":
                        if (Boolean.TRUE.equals(call.arguments))
                            getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
                        else getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
                        reply.success(null);
                        return;
                    case "backgroundStatus":
                        reply.success(backgroundStatus());
                        return;
                    case "openBattery":
                        openBattery(reply);
                        return;
                    case "openNotifications":
                        openNotifications(reply);
                        return;
                    case "shareLog":
                        shareLog(reply);
                        return;
                    case "openOutput":
                        openOutput(call.arguments, reply);
                        return;
                    case "shareOutput":
                        shareOutput(call.arguments, reply);
                        return;
                    case "sponsor":
                        sponsor(reply);
                        return;
                    case "openUpdate":
                        String url = String.valueOf(call.arguments);
                        if (isReleaseUrl(url)) openLink(url, reply);
                        else reply.error("update", "无效的更新链接", null);
                        return;
                    case "github":
                        openLink(GITHUB_URL, reply);
                        return;
                    case "website":
                        website(reply);
                        return;
                    case "thumbnail":
                        ThumbnailLoader.load(FlutterHome.this, (java.util.Map<?, ?>)call.arguments, reply);
                        return;
                    case "saveSponsor":
                        saveSponsor(reply);
                        return;
                    case "pick":
                    case "permissions":
                    case "export":
                        if (pending != null) { reply.error("busy","请先完成上一次选择", null); return; }
                        pending = reply;
                        if ("permissions".equals(call.method)) {
                            String perm = Build.VERSION.SDK_INT >= 33 ? "android.permission.POST_NOTIFICATIONS"
                                 : Build.VERSION.SDK_INT < 29 ? "android.permission.WRITE_EXTERNAL_STORAGE" : null;
                            if (perm == null || checkSelfPermission(perm) == PackageManager.PERMISSION_GRANTED)
                                complete(true);
                            else requestPermissions(new String[]{perm},PERMISSION);
                        } else if ("pick".equals(call.method)) {
                            pendingPicker = call.arguments instanceof Map
                                    ? (Map<?, ?>)call.arguments : Collections.emptyMap();
                            images = Boolean.TRUE.equals(pendingPicker.get("images"))
                                    || Boolean.TRUE.equals(call.arguments);
                            Intent pick = new Intent(Intent.ACTION_OPEN_DOCUMENT)
                                .addCategory(Intent.CATEGORY_OPENABLE).setType(images ? "image/*" : "video/*")
                                .putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true)
                                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION);
                            startActivityForResult(pick,PICK);
                        } else {
                            Intent save = new Intent(Intent.ACTION_CREATE_DOCUMENT).setType("text/plain")
                                .addCategory(Intent.CATEGORY_OPENABLE).putExtra(Intent.EXTRA_TITLE,"ALHPro-日志-" + appVersion() + ".txt");
                            startActivityForResult(save,EXPORT);
                        }
                        return;
                    default:
                        dispatch(call.method,(String)call.arguments,reply);
                }
            } catch (Exception e) {
                if (pending == reply) {
                    pending = null;
                    pendingPicker = null;
                }
                reply.error("android",e.toString(),null);
            }
        }});
    }

    private void complete(Object value) {
        MethodChannel.Result r = pending;
        pending = null;
        pendingPicker = null;
        if (r != null) r.success(value);
    }

    private Map<String, Boolean> backgroundStatus() {
        boolean battery = false;
        try {
            PowerManager power = (PowerManager) getSystemService(POWER_SERVICE);
            if (power != null && power.isIgnoringBatteryOptimizations(getPackageName())) {
                battery = true;
                if (Build.VERSION.SDK_INT >= 28) {
                    ActivityManager activity = (ActivityManager) getSystemService(ACTIVITY_SERVICE);
                    if (activity != null && activity.isBackgroundRestricted()) battery = false;
                }
            }
        } catch (Exception ignored) {
            battery = false;
        }
        boolean notifications = false;
        try {
            NotificationManager manager = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
            if (manager != null && manager.areNotificationsEnabled()) {
                boolean allowed = Build.VERSION.SDK_INT < 33
                    || checkSelfPermission("android.permission.POST_NOTIFICATIONS") == PackageManager.PERMISSION_GRANTED;
                if (allowed) {
                    if (Build.VERSION.SDK_INT >= 26) {
                        NotificationChannel channel = manager.getNotificationChannel(NOTIFY_CHANNEL);
                        notifications = channel == null || channel.getImportance() != NotificationManager.IMPORTANCE_NONE;
                    } else {
                        notifications = true;
                    }
                }
            }
        } catch (Exception ignored) {
            notifications = false;
        }
        Map<String, Boolean> result = new HashMap<>();
        result.put("battery", battery);
        result.put("notifications", notifications);
        return result;
    }

    private void openBattery(MethodChannel.Result reply) {
        String pkg = getPackageName();
        boolean ignoring = false;
        boolean restricted = false;
        try {
            PowerManager power = (PowerManager) getSystemService(POWER_SERVICE);
            ignoring = power != null && power.isIgnoringBatteryOptimizations(pkg);
            if (Build.VERSION.SDK_INT >= 28) {
                ActivityManager activity = (ActivityManager) getSystemService(ACTIVITY_SERVICE);
                restricted = activity != null && activity.isBackgroundRestricted();
            }
        } catch (Exception ignored) { }
        Intent details = new Intent("android.settings.APPLICATION_DETAILS_SETTINGS", Uri.parse("package:" + pkg));
        Intent request = new Intent("android.settings.REQUEST_IGNORE_BATTERY_OPTIMIZATIONS", Uri.parse("package:" + pkg));
        Intent list = new Intent("android.settings.IGNORE_BATTERY_OPTIMIZATION_SETTINGS");
        Intent[] attempts = (ignoring && restricted)
            ? new Intent[] { details, request, list }
            : new Intent[] { request, list, details };
        for (Intent intent : attempts) {
            try {
                startActivity(intent);
                reply.success(true);
                return;
            } catch (Exception ignored) { }
        }
        reply.error("settings", "打不开电池优化设置", null);
    }

    private void openNotifications(MethodChannel.Result reply) {
        if (Build.VERSION.SDK_INT >= 33
                && checkSelfPermission("android.permission.POST_NOTIFICATIONS") != PackageManager.PERMISSION_GRANTED) {
            SharedPreferences prefs = getSharedPreferences("alh_native", MODE_PRIVATE);
            boolean asked = prefs.getBoolean("notify_permission_asked", false);
            if (asked && !shouldShowRequestPermissionRationale("android.permission.POST_NOTIFICATIONS")) {
                openNotificationSettings(reply);
                return;
            }
            if (notifyPending != null) {
                reply.error("busy", "请先完成上一次操作", null);
                return;
            }
            prefs.edit().putBoolean("notify_permission_asked", true).apply();
            notifyPending = reply;
            try {
                requestPermissions(new String[] {"android.permission.POST_NOTIFICATIONS"}, NOTIFY_PERMISSION);
            } catch (Exception e) {
                notifyPending = null;
                reply.error("permission", e.getMessage() != null ? e.getMessage() : e.toString(), null);
            }
            return;
        }
        openNotificationSettings(reply);
    }

    private void openNotificationSettings(MethodChannel.Result reply) {
        try {
            Intent intent = new Intent("android.settings.APP_NOTIFICATION_SETTINGS");
            intent.putExtra("android.provider.extra.APP_PACKAGE", getPackageName());
            intent.putExtra("app_package", getPackageName());
            intent.putExtra("app_uid", android.os.Process.myUid());
            startActivity(intent);
            reply.success(true);
            return;
        } catch (Exception ignored) { }
        try {
            startActivity(new Intent("android.settings.APPLICATION_DETAILS_SETTINGS", Uri.parse("package:" + getPackageName())));
            reply.success(true);
        } catch (Exception e) {
            reply.error("settings", "打不开通知设置", null);
        }
    }

    private void sponsor(MethodChannel.Result reply) {
        openLink(SPONSOR_URL, reply);
    }

    private static boolean isReleaseUrl(String url) {
        String releases = GITHUB_URL + "/releases";
        String mirror = "https://gh-proxy.com/";
        String version = "[0-9]{1,9}(?:\\.[0-9]{1,9}){2}";
        if (url.equals(releases) || url.matches(java.util.regex.Pattern.quote(releases) + "/tag/[vV]?" + version)) return true;
        if (url.startsWith(mirror)) url = url.substring(mirror.length());
        return url.startsWith(releases) && url.substring(releases.length()).matches(
            "/download/[vV]?" + version + "/ALH-Pro-Mobile(?:-" + version + ")?\\.apk");
    }

    private void website(MethodChannel.Result reply) {
        openLink(WEBSITE_URL, reply);
    }

    private void openLink(String url, MethodChannel.Result reply) {
        try {
            startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse(url)));
            reply.success(true);
        } catch (Exception e) {
            reply.error("browser", "未找到可用的浏览器。你可以在浏览器中手动访问:\n\n" + url, null);
        }
    }

    private static String safeMediaMime(String raw) {
        if (raw == null) return null;
        String value = raw.trim().toLowerCase(Locale.US);
        switch (value) {
            case "image/png":
            case "image/jpeg":
            case "video/mp4":
            case "image/*":
            case "video/*":
                return value;
            default:
                return null;
        }
    }

    private static String inferMediaMime(String raw) {
        if (raw == null) return null;
        String lower = raw.toLowerCase(Locale.US);
        if (lower.endsWith(".png")) return "image/png";
        if (lower.endsWith(".jpg") || lower.endsWith(".jpeg")) return "image/jpeg";
        if (lower.endsWith(".mp4")) return "video/mp4";
        return null;
    }

    private Uri resolveOutputUri(String raw) {
        if (raw == null) return null;
        String trimmed = raw.trim();
        if (trimmed.isEmpty()) return null;
        if (trimmed.startsWith("content://")) {
            Uri parsed = Uri.parse(trimmed);
            return "content".equals(parsed.getScheme()) ? parsed : null;
        }
        File file = new File(trimmed);
        if (!file.isFile()) return null;
        return ShareProvider.outputUriFor(this, file);
    }

    private void openOutput(Object args, MethodChannel.Result reply) {
        if (!(args instanceof Map<?, ?>)) {
            reply.error("open", "找不到已保存的成品文件", null);
            return;
        }
        Map<?, ?> map = (Map<?, ?>) args;
        String rawUri = map.get("uri") instanceof String ? (String) map.get("uri") : null;
        String mime = safeMediaMime(map.get("mime") instanceof String ? (String) map.get("mime") : null);
        if (mime == null) mime = inferMediaMime(rawUri);
        if (mime == null) mime = "*/*";
        Uri target = resolveOutputUri(rawUri);
        if (target == null) {
            reply.error("open", "找不到已保存的成品文件", null);
            return;
        }
        Intent view = new Intent(Intent.ACTION_VIEW);
        view.setDataAndType(target, mime);
        view.setClipData(ClipData.newUri(getContentResolver(), "ALH Pro", target));
        view.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        try {
            startActivity(view);
            reply.success(true);
        } catch (ActivityNotFoundException ignored) {
            try {
                Intent chooser = Intent.createChooser(view, "打开方式");
                chooser.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
                startActivity(chooser);
                reply.success(true);
            } catch (Exception e) {
                reply.error("open", "未找到可打开此文件的应用", null);
            }
        } catch (Exception e) {
            reply.error("open", "无法打开成品文件", null);
        }
    }

    private void shareOutput(Object args, MethodChannel.Result reply) {
        if (!(args instanceof Map<?, ?>)) {
            reply.error("share", "找不到可分享的成品文件", null);
            return;
        }
        Map<?, ?> map = (Map<?, ?>) args;
        Object rawUris = map.get("uris");
        if (!(rawUris instanceof List<?>)) {
            reply.error("share", "找不到可分享的成品文件", null);
            return;
        }
        ArrayList<Uri> resolved = new ArrayList<>();
        boolean allImage = true;
        boolean allVideo = true;
        for (Object item : (List<?>) rawUris) {
            if (!(item instanceof String)) continue;
            String raw = (String) item;
            Uri u = resolveOutputUri(raw);
            if (u == null) continue;
            resolved.add(u);
            String m = getContentResolver().getType(u);
            if (m == null) m = inferMediaMime(raw);
            if (m == null || !m.startsWith("image/")) allImage = false;
            if (m == null || !m.startsWith("video/")) allVideo = false;
        }
        if (resolved.isEmpty()) {
            reply.error("share", "找不到可分享的成品文件", null);
            return;
        }
        String hintMime = safeMediaMime(map.get("mime") instanceof String ? (String) map.get("mime") : null);
        String shareMime;
        if (resolved.size() == 1) {
            shareMime = hintMime != null ? hintMime : getContentResolver().getType(resolved.get(0));
            if (shareMime == null) shareMime = "*/*";
        } else if (allImage) {
            shareMime = "image/*";
        } else if (allVideo) {
            shareMime = "video/*";
        } else {
            shareMime = "*/*";
        }
        Intent send = resolved.size() == 1 ? new Intent(Intent.ACTION_SEND) : new Intent(Intent.ACTION_SEND_MULTIPLE);
        send.setType(shareMime);
        ClipData clip = ClipData.newUri(getContentResolver(), "ALH Pro", resolved.get(0));
        if (resolved.size() == 1) {
            send.putExtra(Intent.EXTRA_STREAM, resolved.get(0));
        } else {
            send.putParcelableArrayListExtra(Intent.EXTRA_STREAM, resolved);
            for (int i = 1; i < resolved.size(); i++) {
                clip.addItem(new ClipData.Item(resolved.get(i)));
            }
        }
        send.setClipData(clip);
        send.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        try {
            Intent chooser = Intent.createChooser(send, "分享成品");
            chooser.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
            startActivity(chooser);
            reply.success(true);
        } catch (Exception e) {
            reply.error("share", "无法打开分享面板", null);
        }
    }

    private String appVersion() {
        try {
            String version = getPackageManager().getPackageInfo(getPackageName(), 0).versionName;
            if (version != null && !version.isEmpty()) {
                return version.replaceAll("[^0-9A-Za-z._-]", "_");
            }
        } catch (Exception ignored) { }
        return "未知";
    }

    private void shareLog(MethodChannel.Result reply) {
        if (logSharing) {
            reply.error("busy", "正在准备分享", null);
            return;
        }
        logSharing = true;
        files.execute(new Runnable() { public void run() {
            File created = null;
            try {
                final File dir = ShareProvider.shareDir(FlutterHome.this);
                File[] old = dir.listFiles();
                if (old != null) {
                    for (File f : old) {
                        if (f.isFile() && f.getName().startsWith("ALHPro-日志-") && f.getName().endsWith(".txt") && System.currentTimeMillis()-f.lastModified() > 3600000L) {
                            try { f.delete(); } catch (Exception ignored) { }
                        }
                    }
                }
                String name = "ALHPro-日志-" + appVersion() + "-" + new SimpleDateFormat("yyyyMMdd-HHmmss-SSS", Locale.US).format(new Date()) + ".txt";
                final File out = new File(dir, name);
                if (out.exists()) out.delete();
                created = out;
                final Uri uri = ShareProvider.uriFor(out);
                Bundle b = getContentResolver().call(ENGINE_URI, "writeLog", JSONObject.quote(uri.toString()), null);
                if (b == null) throw new IllegalStateException("无法连接处理引擎");
                if (b.containsKey("error")) throw new IllegalStateException(b.getString("error"));
                if (!out.isFile() || out.length() <= 0) throw new IllegalStateException("还没有日志文件");
                final File shared = out;
                runOnUiThread(new Runnable() { public void run() {
                    try {
                        if (bridge == null) {
                            try { shared.delete(); } catch (Exception ignored) { }
                            return;
                        }
                        Intent send = new Intent(Intent.ACTION_SEND);
                        send.setType("text/plain");
                        send.putExtra(Intent.EXTRA_STREAM, uri);
                        send.putExtra(Intent.EXTRA_SUBJECT, "ALH Pro 日志");
                        send.setClipData(ClipData.newUri(getContentResolver(), "ALH Pro 日志", uri));
                        send.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
                        Intent chooser = Intent.createChooser(send, "分享日志");
                        chooser.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
                        startActivity(chooser);
                        reply.success(true);
                    } catch (Exception e) {
                        try { shared.delete(); } catch (Exception ignored) { }
                        reply.error("share", "无法打开分享选择器: " + (e.getMessage() != null ? e.getMessage() : e.toString()), null);
                    } finally {
                        logSharing = false;
                    }
                }});
            } catch (final Exception e) {
                if (created != null) {
                    try { created.delete(); } catch (Exception ignored) { }
                }
                runOnUiThread(new Runnable() { public void run() {
                    logSharing = false;
                    if (bridge != null) reply.error("share", e.getMessage() != null ? e.getMessage() : e.toString(), null);
                }});
            }
        }});
    }

    private void saveSponsor(MethodChannel.Result reply) {
        if (Build.VERSION.SDK_INT < 29
                && checkSelfPermission("android.permission.WRITE_EXTERNAL_STORAGE") != PackageManager.PERMISSION_GRANTED) {
            if (savePending != null) {
                reply.error("busy", "请先完成上一次操作", null);
                return;
            }
            savePending = reply;
            try {
                requestPermissions(new String[] {"android.permission.WRITE_EXTERNAL_STORAGE"}, SAVE_PERMISSION);
            } catch (Exception e) {
                savePending = null;
                reply.error("permission", e.getMessage() != null ? e.getMessage() : e.toString(), null);
            }
            return;
        }
        performSaveSponsor(reply);
    }

    private void performSaveSponsor(final MethodChannel.Result reply) {
        files.execute(new Runnable() { public void run() {
            try {
                saveSponsorNow();
                runOnUiThread(new Runnable() { public void run() {
                    if (bridge != null) reply.success(true);
                }});
            } catch (final Exception e) {
                runOnUiThread(new Runnable() { public void run() {
                    if (bridge != null) reply.error("save", e.getMessage() != null ? e.getMessage() : e.toString(), null);
                }});
            }
        }});
    }

    private void saveSponsorNow() throws Exception {
        String name = "ALHPro_赞赏码_" + new SimpleDateFormat("yyyyMMdd_HHmmss", Locale.US).format(new Date()) + ".jpg";
        if (Build.VERSION.SDK_INT >= 29) {
            InputStream src = openSponsorAsset();
            Uri item = null;
            boolean done = false;
            try {
                ContentValues values = new ContentValues();
                values.put(MediaStore.MediaColumns.DISPLAY_NAME, name);
                values.put(MediaStore.MediaColumns.MIME_TYPE, "image/jpeg");
                values.put(MediaStore.MediaColumns.RELATIVE_PATH, Environment.DIRECTORY_PICTURES + "/ALH Pro");
                values.put(MediaStore.MediaColumns.IS_PENDING, 1);
                item = getContentResolver().insert(MediaStore.Images.Media.EXTERNAL_CONTENT_URI, values);
                if (item == null) throw new IOException("MediaStore 插入失败");
                OutputStream out = getContentResolver().openOutputStream(item, "w");
                if (out == null) throw new IOException("无法打开输出流");
                try {
                    copyStream(src, out);
                } finally {
                    out.close();
                }
                ContentValues publish = new ContentValues();
                publish.put(MediaStore.MediaColumns.IS_PENDING, 0);
                if (getContentResolver().update(item, publish, null, null) != 1) throw new IOException("相册未确认发布");
                done = true;
            } finally {
                try { src.close(); } catch (Exception ignored) { }
                if (!done && item != null) {
                    try { getContentResolver().delete(item, null, null); } catch (Exception ignored) { }
                }
            }
            return;
        }
        InputStream src = openSponsorAsset();
        File file = null;
        boolean done = false;
        try {
            File dir = new File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_PICTURES), "ALH Pro");
            if (!dir.exists() && !dir.mkdirs()) throw new IOException("无法创建相册目录");
            file = new File(dir, uniqueName(dir, name));
            OutputStream out = new FileOutputStream(file);
            try {
                copyStream(src, out);
            } finally {
                out.close();
            }
            done = true;
        } finally {
            try { src.close(); } catch (Exception ignored) { }
            if (!done && file != null) {
                try { file.delete(); } catch (Exception ignored) { }
            }
        }
        try {
            MediaScannerConnection.scanFile(this, new String[] { file.getAbsolutePath() }, new String[] { "image/jpeg" }, null);
        } catch (Exception ignored) { }
    }

    private InputStream openSponsorAsset() throws IOException {
        try {
            return getAssets().open("zanshang.jpg");
        } catch (IOException first) {
            try {
                return getAssets().open("flutter_assets/assets/zanshang.jpg");
            } catch (IOException second) {
                throw new IOException("未随包提供赞赏码图片");
            }
        }
    }

    private static void copyStream(InputStream in, OutputStream out) throws IOException {
        byte[] buffer = new byte[81920];
        int read;
        while ((read = in.read(buffer)) != -1) out.write(buffer, 0, read);
        out.flush();
    }

    private static String uniqueName(File dir, String displayName) {
        if (!new File(dir, displayName).exists()) return displayName;
        int dot = displayName.lastIndexOf('.');
        String base = dot > 0 ? displayName.substring(0, dot) : displayName;
        String ext = dot > 0 ? displayName.substring(dot) : "";
        for (int i = 1; i < 1000; i++) {
            String candidate = base + "_" + i + ext;
            if (!new File(dir, candidate).exists()) return candidate;
        }
        return base + "_" + System.currentTimeMillis() + ext;
    }

    @Override public void onRequestPermissionsResult(int code,String[] permissions,int[] grants) {
        super.onRequestPermissionsResult(code,permissions,grants);
        if (code == SAVE_PERMISSION) {
            MethodChannel.Result r = savePending;
            savePending = null;
            if (r == null) return;
            if (grants.length > 0 && grants[0] == PackageManager.PERMISSION_GRANTED) performSaveSponsor(r);
            else r.error("permission", "未授予存储权限，无法保存到相册", null);
            return;
        }
        if (code == NOTIFY_PERMISSION) {
            MethodChannel.Result r = notifyPending;
            notifyPending = null;
            if (r != null) r.success(true);
            return;
        }
        if(code==PERMISSION) complete(grants.length>0 && grants[0]==PackageManager.PERMISSION_GRANTED);
    }

    private void dispatch(String method,String json,MethodChannel.Result reply) {
        ExecutorService queue = ("cache".equals(method) || "writeLog".equals(method)) ? files : work;
        queue.execute(new Runnable(){ public void run(){
            try {
                Bundle b = getContentResolver().call(Uri.parse("content://com.alhhh.alhpro.engine"), method, json, null);
                if (b == null) throw new IllegalStateException("无法连接处理引擎");
                if (b.containsKey("error")) throw new IllegalStateException(b.getString("error"));
                String result = b.getString("result");
                runOnUiThread(new Runnable(){ public void run(){ if (bridge != null) reply.success(result); }});
            } catch(Exception e) {
                runOnUiThread(new Runnable(){ public void run(){ if (bridge != null) reply.error("engine", e.getMessage(),null); }});
            }
        }});
    }

    private static List<Map<String,Object>> describeFiles(ContentResolver resolver, List<Uri> uris, String fallback) {
        List<Map<String,Object>> items = new ArrayList<>(uris.size());
        for (Uri u : uris) {
            String name = fallback + " " + (items.size() + 1);
            long size = 0;
            if (resolver != null) {
                if (Thread.currentThread().isInterrupted()) break;
                try(Cursor c=resolver.query(u,new String[]{OpenableColumns.DISPLAY_NAME,OpenableColumns.SIZE},null,null,null)) {
                    if(c!=null && c.moveToFirst()) {
                        int n = c.getColumnIndex(OpenableColumns.DISPLAY_NAME);
                        int bytes = c.getColumnIndex(OpenableColumns.SIZE);
                        if(n>=0 && !c.isNull(n)) name=c.getString(n);
                        if(bytes>=0 && !c.isNull(bytes)) size=Math.max(0,c.getLong(bytes));
                    }
                } catch(Exception ignored) {}
            }
            Map<String,Object> item = new HashMap<>();
            item.put("uri",u.toString());
            item.put("name",name);
            item.put("size",size);
            items.add(item);
        }
        return items;
    }

    private static void persistReadPermissions(ContentResolver resolver, List<Uri> uris, Map<?, ?> picker) {
        if (resolver == null || uris == null || uris.isEmpty()) return;
        // 为旧系统留出余量。超出持久化预算的素材仍可用本次选择的临时授权读取。
        final int budget = 120;
        Set<Uri> keep = new LinkedHashSet<>(uris);
        keep.remove(null);
        Set<Uri> pendingReads = new LinkedHashSet<>(keep);
        // 其他页面和之前已选择的素材仅参与保护，不重复请求授权。
        Object retained = picker.get("keep");
        if (retained instanceof List) {
            for (Object uri : (List<?>)retained)
                if (uri instanceof String) keep.add(Uri.parse((String)uri));
        }
        Set<Uri> existing = new HashSet<>();
        int remaining = 0;
        try {
            List<UriPermission> persisted = new ArrayList<>(resolver.getPersistedUriPermissions());
            for (UriPermission perm : persisted) {
                Uri target = perm.getUri();
                if (target == null) continue;
                existing.add(target);
                if (perm.isReadPermission()) pendingReads.remove(target);
            }
            remaining = existing.size();
            int newCount = 0;
            for (Uri target : pendingReads) if (!existing.contains(target)) newCount++;
            if (newCount > 0 && remaining + newCount > 96 && !Boolean.TRUE.equals(picker.get("busy"))) {
                int targetMax = Math.min(64, Math.max(0, budget - newCount));
                Collections.sort(persisted, new Comparator<UriPermission>() {
                    @Override public int compare(UriPermission a, UriPermission b) {
                        return Long.compare(a.getPersistedTime(), b.getPersistedTime());
                    }
                });
                for (UriPermission perm : persisted) {
                    if (remaining <= targetMax) break;
                    Uri target = perm.getUri();
                    if (target == null || keep.contains(target) || !perm.isReadPermission() || perm.isWritePermission()) continue;
                    try {
                        resolver.releasePersistableUriPermission(target, Intent.FLAG_GRANT_READ_URI_PERMISSION);
                        if (existing.remove(target)) remaining--;
                    } catch (RuntimeException ignored) {}
                }
            }
        } catch (RuntimeException ignored) {}
        for (Uri u : pendingReads) {
            if (remaining >= budget && !existing.contains(u)) continue;
            try {
                resolver.takePersistableUriPermission(u, Intent.FLAG_GRANT_READ_URI_PERMISSION);
                if (existing.add(u)) remaining++;
            } catch (RuntimeException ignored) {}
        }
    }

    @Override protected void onActivityResult(int code,int status,Intent data) {
        super.onActivityResult(code,status,data);
        if ((code!=PICK && code!=EXPORT) || pending==null) return;
        if (status!=Activity.RESULT_OK || data==null) {complete(null); return;}
        MethodChannel.Result reply = pending;
        pending = null;
        if (code == EXPORT) {
            dispatch("writeLog",JSONObject.quote(String.valueOf(data.getData())),reply);
            return;
        }
        final Map<?, ?> picker = pendingPicker == null ? Collections.emptyMap() : pendingPicker;
        pendingPicker = null;
        final String fallback = images ? "图片" : "视频";
        final ContentResolver resolver = getApplicationContext().getContentResolver();
        final MethodChannel owner = bridge;
        documents.execute(new Runnable(){ public void run(){
            try { android.os.Process.setThreadPriority(android.os.Process.THREAD_PRIORITY_BACKGROUND); }
            catch (RuntimeException ignored) {}
            List<Map<String,Object>> items = new ArrayList<>();
            try {
                Set<Uri> uris = new LinkedHashSet<>();
                ClipData clips = data.getClipData();
                if (clips != null) {
                    for(int i=0;i<clips.getItemCount();i++) uris.add(clips.getItemAt(i).getUri());
                } else if (data.getData()!=null) uris.add(data.getData());
                final List<Uri> valid = new ArrayList<>();
                for (Uri u : uris) {
                    if (u != null && "content".equals(u.getScheme())) valid.add(u);
                }
                if ((data.getFlags() & Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION) != 0)
                    persistReadPermissions(resolver, valid, picker);
                if (isDestroyed()) return;
                Future<List<Map<String,Object>>> lookup = null;
                try {
                    lookup = metadata.submit(new Callable<List<Map<String,Object>>>() {
                        public List<Map<String,Object>> call() {
                            return describeFiles(resolver, valid, fallback);
                        }
                    });
                    items.addAll(lookup.get(1200, TimeUnit.MILLISECONDS));
                } catch (TimeoutException | RejectedExecutionException | ExecutionException unavailable) {
                    if (lookup != null) lookup.cancel(true);
                    items.addAll(describeFiles(null, valid, fallback));
                } catch (InterruptedException interrupted) {
                    if (lookup != null) lookup.cancel(true);
                    Thread.currentThread().interrupt();
                    items.addAll(describeFiles(null, valid, fallback));
                }
                runOnUiThread(new Runnable(){ public void run(){
                    if (bridge==owner && !isDestroyed()) reply.success(items);
                }});
            } catch (RuntimeException | OutOfMemoryError badSelection) {
                runOnUiThread(new Runnable(){ public void run(){
                    if (bridge==owner && !isDestroyed()) reply.error("import","无法读取所选文件，请分批选择或换用本地文件",null);
                }});
            }
        }});
    }

    @Override public void onTrimMemory(int level) {
        super.onTrimMemory(level);
        if (level >= ComponentCallbacks2.TRIM_MEMORY_RUNNING_LOW) ThumbnailLoader.trim();
    }

    @Override public void cleanUpFlutterEngine(FlutterEngine engine) {
        if (kyantDock != null) kyantDock.dispose();
        kyantDock = null;
        if(bridge!=null) bridge.setMethodCallHandler(null);
        bridge=null;
        pending=null;
        savePending=null;
        notifyPending=null;
        super.cleanUpFlutterEngine(engine);
    }

    public static final class ShareProvider extends ContentProvider {
        static final String AUTHORITY = "com.alhhh.alhpro.share";
        private static final String DIR = "share_logs";

        static File shareDir(Context context) throws IOException {
            File base = context.getCacheDir();
            if (base == null) throw new IOException("缓存目录不可用");
            File dir = new File(base, DIR);
            if (!dir.isDirectory() && !dir.mkdirs()) throw new IOException("无法创建分享缓存目录");
            return dir;
        }

        static Uri uriFor(File file) {
            return new Uri.Builder().scheme("content").authority(AUTHORITY).appendPath(file.getName()).build();
        }

        private static File outputRoot(Context context, String scope) {
            if ("priv_pic".equals(scope)) {
                File base = context.getExternalFilesDir(Environment.DIRECTORY_PICTURES);
                return base == null ? null : new File(base, "ALH Pro");
            }
            if ("priv_mov".equals(scope)) {
                File base = context.getExternalFilesDir(Environment.DIRECTORY_MOVIES);
                return base == null ? null : new File(base, "ALH Pro");
            }
            if (Build.VERSION.SDK_INT < 29 && "pub_pic".equals(scope)) {
                return new File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_PICTURES), "ALH Pro");
            }
            if (Build.VERSION.SDK_INT < 29 && "pub_mov".equals(scope)) {
                return new File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_MOVIES), "ALH Pro");
            }
            return null;
        }

        private static boolean isAllowedMediaName(String name) {
            if (name == null || name.isEmpty() || name.contains("..") || name.indexOf('/') >= 0 || name.indexOf('\\') >= 0) {
                return false;
            }
            String lower = name.toLowerCase(Locale.US);
            return lower.endsWith(".png") || lower.endsWith(".jpg") || lower.endsWith(".jpeg") || lower.endsWith(".mp4");
        }

        static Uri outputUriFor(Context context, File file) {
            if (file == null || !isAllowedMediaName(file.getName())) return null;
            String[] scopes = Build.VERSION.SDK_INT < 29
                ? new String[] { "priv_pic", "priv_mov", "pub_pic", "pub_mov" }
                : new String[] { "priv_pic", "priv_mov" };
            try {
                String target = file.getCanonicalPath();
                for (String scope : scopes) {
                    File root = outputRoot(context, scope);
                    if (root == null) continue;
                    String base = root.getCanonicalPath();
                    if (target.startsWith(base + File.separator)) {
                        return new Uri.Builder().scheme("content").authority(AUTHORITY)
                            .appendPath(scope).appendPath(file.getName()).build();
                    }
                }
            } catch (IOException ignored) { }
            return null;
        }

        private static File fileFor(Context context, Uri uri) throws FileNotFoundException {
            if (uri == null || !AUTHORITY.equals(uri.getAuthority())) throw new FileNotFoundException("无效的分享地址");
            List<String> segments = uri.getPathSegments();
            if (segments == null) throw new FileNotFoundException("无效的分享文件");
            try {
                if (segments.size() == 1) {
                    String name = segments.get(0);
                    if (name == null || !name.startsWith("ALHPro-日志-") || !name.endsWith(".txt")
                            || name.indexOf('/') >= 0 || name.indexOf('\\') >= 0) throw new FileNotFoundException("无效的分享文件");
                    File dir = shareDir(context);
                    File file = new File(dir, name);
                    String base = dir.getCanonicalPath();
                    String path = file.getCanonicalPath();
                    if (!path.startsWith(base + File.separator)) throw new FileNotFoundException("无效的分享文件");
                    return file;
                }
                if (segments.size() == 2) {
                    String scope = segments.get(0);
                    String name = segments.get(1);
                    if (!isAllowedMediaName(name)) throw new FileNotFoundException("无效的分享文件");
                    File dir = outputRoot(context, scope);
                    if (dir == null) throw new FileNotFoundException("无效的分享文件");
                    File file = new File(dir, name);
                    String base = dir.getCanonicalPath();
                    String path = file.getCanonicalPath();
                    if (!path.startsWith(base + File.separator)) throw new FileNotFoundException("无效的分享文件");
                    return file;
                }
                throw new FileNotFoundException("无效的分享文件");
            } catch (IOException e) {
                throw new FileNotFoundException(e.getMessage());
            }
        }

        @Override public boolean onCreate() { return true; }

        @Override public String getType(Uri uri) {
            if (uri == null) return null;
            String last = uri.getLastPathSegment();
            if (last == null) return "application/octet-stream";
            String lower = last.toLowerCase(Locale.US);
            if (lower.endsWith(".txt")) return "text/plain";
            if (lower.endsWith(".png")) return "image/png";
            if (lower.endsWith(".jpg") || lower.endsWith(".jpeg")) return "image/jpeg";
            if (lower.endsWith(".mp4")) return "video/mp4";
            return "application/octet-stream";
        }

        @Override public ParcelFileDescriptor openFile(Uri uri, String mode) throws FileNotFoundException {
            Context context = getContext();
            if (context == null) throw new FileNotFoundException("上下文不可用");
            File file = fileFor(context, uri);
            boolean isLog = uri.getPathSegments() != null && uri.getPathSegments().size() == 1;
            String m = mode == null ? "r" : mode;
            int flags;
            if ("r".equals(m)) {
                if (!file.isFile()) throw new FileNotFoundException("分享文件不存在");
                flags = ParcelFileDescriptor.MODE_READ_ONLY;
            } else if (isLog && "wt".equals(m)) {
                if (Binder.getCallingUid() != android.os.Process.myUid()) throw new SecurityException("只读分享");
                flags = ParcelFileDescriptor.MODE_WRITE_ONLY | ParcelFileDescriptor.MODE_CREATE | ParcelFileDescriptor.MODE_TRUNCATE;
            } else {
                throw new SecurityException("只读分享");
            }
            return ParcelFileDescriptor.open(file, flags);
        }

        @Override public Cursor query(Uri uri, String[] projection, String selection, String[] selectionArgs, String sortOrder) {
            Context context = getContext();
            if (context == null) return null;
            File file;
            try {
                file = fileFor(context, uri);
            } catch (FileNotFoundException e) {
                return null;
            }
            if (!file.isFile()) return null;
            String[] requested = projection == null
                ? new String[] { OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE } : projection;
            String[] columns = new String[requested.length];
            Object[] values = new Object[requested.length];
            for (int i = 0; i < requested.length; i++) {
                columns[i] = requested[i];
                if (OpenableColumns.DISPLAY_NAME.equals(requested[i])) values[i] = file.getName();
                else if (OpenableColumns.SIZE.equals(requested[i])) values[i] = file.length();
                else values[i] = null;
            }
            MatrixCursor cursor = new MatrixCursor(columns, 1);
            cursor.addRow(values);
            return cursor;
        }

        @Override public Uri insert(Uri uri, ContentValues values) { throw new UnsupportedOperationException("只读分享"); }
        @Override public int delete(Uri uri, String selection, String[] selectionArgs) { throw new UnsupportedOperationException("只读分享"); }
        @Override public int update(Uri uri, ContentValues values, String selection, String[] selectionArgs) { throw new UnsupportedOperationException("只读分享"); }
    }
}
