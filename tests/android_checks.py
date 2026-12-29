"""Check the universal APK, optionally running its own libraries on a disposable x64 AVD."""

import argparse
import contextlib
import os
from pathlib import Path
import re
import struct
import subprocess
import tempfile
import time
import uuid
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
SDK = Path(os.environ.get("ANDROID_HOME") or os.environ.get("ANDROID_SDK_ROOT", ""))
PKG = "com.alhhh.alhpro"
LAUNCH_TARGET = re.compile(r"(?<![\w.])" + re.escape(PKG) + r"(?:\.FlutterHome)?(?![\w.])")


def require(value, description):
    if not value:
        raise RuntimeError(description)


def command(*args, timeout=90):
    result = subprocess.run(
        [str(a) for a in args],
        capture_output=True,
        timeout=timeout,
        text=True,
        encoding="utf-8",
        errors="replace",
    )
    if result.returncode:
        raise RuntimeError(
            f"{args[0]} exit {result.returncode}\n{result.stdout[-1500:]}\n{result.stderr[-1500:]}"
        )
    return result.stdout.strip()


def newest(parent, required):
    candidates = [
        p
        for p in parent.iterdir()
        if re.fullmatch(r"\d+(\.\d+)*", p.name) and (p / required).is_file()
    ]
    require(candidates, f"Missing {required} below {parent}")
    return max(candidates, key=lambda p: tuple(map(int, p.name.split("."))))


def verify_elf(archive, name, machine):
    with archive.open(name) as lib:
        header = lib.read(64)
        require(
            header[:6] == b"\x7fELF\x02\x01"
            and struct.unpack_from("<H", header, 18)[0] == machine,
            f"Wrong architecture for {name}",
        )
        offset = struct.unpack_from("<Q", header, 32)[0]
        size, entries = struct.unpack_from("<HH", header, 54)
        require(64 <= offset <= 65536 and size == 56 and 1 <= entries <= 1024, name)
        lib.read(offset - 64)
        loads = 0
        for _ in range(entries):
            kind, _, start, address, _, _, _, alignment = struct.unpack(
                "<II6Q", lib.read(size)
            )
            if kind == 1:
                loads += 1
                require(
                    alignment >= 16384 and (address - start) % 16384 == 0,
                    f"Unaligned PT_LOAD in {name}",
                )
        require(loads, f"Missing loadable segments in {name}")


def inspect(apk, expected_cert):
    build = newest(SDK / "build-tools", "apksigner.bat")
    signer = command(
        build / "apksigner.bat", "verify", "--verbose", "--print-certs", apk
    )
    certs = re.findall(
        r"Signer #\d+ certificate SHA-256 digest: ([0-9a-fA-F]+)", signer
    )
    require(
        len(certs) == 1
        and "Verified using v2 scheme (APK Signature Scheme v2): true" in signer,
        "Expected a single verified v2 signer",
    )
    if expected_cert:
        require(
            certs[0].lower() == expected_cert.replace(":", "").lower(),
            "Signing certificate mismatch",
        )
    print(
        "PASS APK signature",
        "debug" if "CN=Android Debug" in signer else "non-debug",
        "SHA256",
        certs[0],
        "(pinned)" if expected_cert else "(no baseline supplied)",
    )
    badging = command(build / "aapt.exe", "dump", "badging", apk)
    project = ET.parse(ROOT / "ALHProMobile/ALHProMobile.csproj")
    version = project.findtext(".//ApplicationDisplayVersion")
    code = project.findtext(".//ApplicationVersion")
    api = project.findtext(".//SupportedOSPlatformVersion")
    require(
        f"package: name='{PKG}' versionCode='{code}' versionName='{version}'" in badging
        and f"sdkVersion:'{api}'" in badging
        and f"launchable-activity: name='{PKG}.FlutterHome'" in badging,
        "Package, version, minimum SDK or launcher mismatch",
    )
    manifest = command(build / "aapt.exe", "dump", "xmltree", apk, "AndroidManifest.xml")
    authorities = set(re.findall(r'android:authorities[^=]*="([^"]+)"', manifest))
    for suffix in ("engine", "share"):
        scoped = {a for a in authorities if a.endswith("." + suffix)}
        require(scoped == {PKG + "." + suffix}, f"Provider mismatch for {suffix}: {scoped}")
    print("PASS isolated providers", PKG)
    require("application-debuggable" not in badging, "Expected a release configuration")
    require(
        f"version: {version}+{code}"
        in (ROOT / "flutter_ui/pubspec.yaml").read_text("utf-8").splitlines(),
        "Flutter version mismatch",
    )
    print("PASS Android/Flutter version, launcher and minimum API", version, code, api)
    with zipfile.ZipFile(apk) as archive:
        require(archive.testzip() is None, "APK payload CRC mismatch")
        names = set(archive.namelist())
        require(len(names) == len(archive.infolist()), "Duplicate APK entry")
        for resource in (
            "assets/logo.png",
            "shaders/dock_glass.frag",
            "shaders/dock_surface.frag",
        ):
            require(
                archive.getinfo("assets/flutter_assets/" + resource).file_size > 0,
                resource,
            )
        # The two engines use different folders. Compare paths as well as
        # bytes so a missing RIFE weight cannot pass as a working APK.
        source = ROOT / "ALHProMobile/Assets/models"
        models = {}
        for kind in ("upx", "video"):
            files = [f for f in (source / kind).glob("*") if f.suffix in (".bin", ".param")]
            require(any(f.suffix == ".bin" for f in files), f"Missing {kind} weights")
            models.update({f"assets/models/{kind}/{f.name}": f for f in files})
        require(
            set(models)
            == {
                n
                for n in names
                if n.startswith("assets/models/") and n.endswith((".bin", ".param"))
            },
            "Model inventory mismatch",
        )
        for entry, file in models.items():
            require(
                archive.read(entry) == file.read_bytes(),
                f"Stale packaged model {file.name}",
            )
        print("PASS model paths and bytes", len(models), "files")
        for abi, cpu in [("arm64-v8a", 183), ("x86_64", 62), ("armeabi-v7a", 40)]:
            prefix = f"lib/{abi}/"
            for lib in [
                "app",
                "flutter",
                "alhift",
                "alhnpu",
                "alhpix",
                "ncnn",
                "rifewarp",
                "alhhevc",
            ]:
                path = prefix + f"lib{lib}.so"
                require(archive.getinfo(path).file_size > 0, path)
                if lib not in ("app", "flutter"):
                    require(
                        archive.read(path)
                        == (
                            ROOT
                            / "ALHProMobile/Platforms/Android/libs"
                            / abi
                            / f"lib{lib}.so"
                        ).read_bytes(),
                        f"Packaged library differs from source {path}",
                    )
            if cpu == 40:
                continue  # 16 KiB checks apply to 64-bit CPU libraries.
            libs = [
                n
                for n in names
                if n.startswith(prefix)
                and n.endswith(".so")
                and not re.search(r"/libQnnHtpV\d+Skel\.so$", n)
            ]
            for name in libs:
                verify_elf(archive, name, cpu)
            print(
                "PASS", abi, len(libs), "ELF files with 16 KiB compatible load segments"
            )
    print("PASS package integrity, three ABIs, shaders and assets")


@contextlib.contextmanager
def isolated_avd(name, port):
    adb = SDK / "platform-tools/adb.exe"
    emulator = SDK / "emulator/emulator.exe"
    serial = f"emulator-{port}"
    require(5554 <= port <= 5682 and port % 2 == 0, "Use an even emulator port")
    require(
        re.fullmatch(r"[a-zA-Z0-9_.-]+", name)
        and name in command(emulator, "-list-avds").splitlines(),
        "Unknown AVD",
    )
    require(serial not in command(adb, "devices"), f"{serial} is already in use")

    def device(*args, timeout=60):
        return command(adb, "-s", serial, *args, timeout=timeout)

    # Guest builds may ignore -prop. Match the listening process to our own
    # emulator launcher and nonce before installing anything or shutting it down.
    token = uuid.uuid4().hex
    marker = "qemu.alh.test"
    proc = subprocess.Popen(
        [
            emulator,
            "-avd",
            name,
            "-port",
            str(port),
            "-read-only",
            "-no-window",
            "-no-audio",
            "-no-boot-anim",
            "-no-snapshot",
            "-memory",
            "3072",
            "-cores",
            "4",
            "-gpu",
            "host",
            "-feature",
            "-Vulkan",
            "-camera-front",
            "none",
            "-camera-back",
            "none",
            "-prop",
            f"{marker}={token}",
        ],
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
    )

    def owns_device():
        query = (
            f"Get-NetTCPConnection -LocalPort {port} -State Listen -ErrorAction SilentlyContinue | "
            "ForEach-Object { Get-CimInstance Win32_Process -Filter ('ProcessId=' + $_.OwningProcess) } | "
            f"Where-Object {{ $_.ParentProcessId -eq {proc.pid} -and $_.CommandLine.Contains('{marker}={token}') }} | "
            "Select-Object -First 1 -ExpandProperty ProcessId"
        )
        return command(
            "powershell.exe",
            "-NoProfile",
            "-NonInteractive",
            "-Command",
            query,
            timeout=60,  # Windows CIM can be slow while the guest is booting.
        ).isdecimal()

    try:
        device("wait-for-device", timeout=90)
        deadline = time.monotonic() + 120
        while device("shell", "getprop", "sys.boot_completed") != "1":
            require(time.monotonic() < deadline, "AVD boot timeout")
            time.sleep(1)
        require(
            owns_device()
            and device("emu", "avd", "name").splitlines()[0].strip() == name,
            "Refusing to touch an unrelated device",
        )
        require(
            device("shell", "getprop", "ro.product.cpu.abi") == "x86_64",
            "Quality harness needs x86_64",
        )
        yield device
    finally:
        try:
            if proc.poll() is None and owns_device():
                device("emu", "kill")
        finally:
            try:
                proc.wait(timeout=15)
            except subprocess.TimeoutExpired:
                proc.terminate()
                proc.wait(timeout=15)


def native(apk, tmp):
    ndk = newest(SDK / "ndk", "toolchains/llvm/prebuilt/windows-x86_64/bin/clang++.exe")
    clang = ndk / "toolchains/llvm/prebuilt/windows-x86_64/bin/clang++.exe"
    with zipfile.ZipFile(apk) as archive:
        for name in ("libalhift.so", "libalhpix.so"):
            (tmp / name).write_bytes(archive.read("lib/x86_64/" + name))
    command(
        clang,
        "--target=x86_64-linux-android24",
        "-O2",
        "-std=c++17",
        "-static-libstdc++",
        ROOT / "tests/alh_quality.cpp",
        "-L" + str(tmp),
        "-lalhift",
        "-lalhpix",
        "-o",
        tmp / "quality",
    )


def hevc_geometry(apk, tmp, device, remote):
    """Check the APK's actual HEVC fallback, including strides and odd block edges."""
    ndk = newest(SDK / "ndk", "toolchains/llvm/prebuilt/windows-x86_64/bin/clang.exe")
    clang = ndk / "toolchains/llvm/prebuilt/windows-x86_64/bin/clang.exe"
    with zipfile.ZipFile(apk) as archive:
        (tmp / "libalhhevc.so").write_bytes(archive.read("lib/x86_64/libalhhevc.so"))
    command(clang, "--target=x86_64-linux-android24", "-O2",
            ROOT / "ALHProMobile/Native/softhevc/smoke.c", "-L" + str(tmp),
            "-lalhhevc", "-o", tmp / "geometry")
    for file in ("libalhhevc.so", "geometry"):
        device("push", tmp / file, remote + "/" + file)
    device("shell", "chmod", "700", remote + "/geometry")
    for w, h, fps in [(5120, 2880, 120), (2160, 2160, 240), (386, 722, 30)]:
        path = tmp / "geometry.hevc"
        raw = tmp / "geometry.yuv"
        device("shell", f"cd {remote} && LD_LIBRARY_PATH=. ./geometry {w} {h} 3 out.hevc 1 {fps}", timeout=180)
        device("pull", remote + "/out.hevc", path)
        size = command("ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries",
                       "stream=width,height", "-of", "csv=p=0", path)
        require(size == f"{w},{h}", f"Wrong HEVC dimensions {size}")
        command("ffmpeg", "-y", "-v", "error", "-xerror", "-i", path, "-fps_mode", "passthrough",
                "-pix_fmt", "yuv420p", "-f", "rawvideo", raw)
        area = w * h
        frame_size = area * 3 // 2
        require(raw.stat().st_size == 3 * frame_size, "Wrong HEVC frame count")
        with raw.open("rb") as stream:
            for i in range(3):
                frame = stream.read(frame_size)
                for y in range(0, h, 9):
                    for x in range(0, w, 31):
                        if not (4 <= (x + i * 13) % 37 <= 32 and 4 <= y % 60 <= 55):
                            continue
                        expected = 16 + ((x + i * 13) // 37 + y // 60) % 9 * 24
                        require(abs(frame[y*w+x] - expected) <= 20, f"Luma mismatch {x},{y}")
                for y in (4, h//2-5):
                    for x in (4, w//2-5):
                        offset = area + y*w//2+x
                        require(abs(frame[offset] - (72 if x < w//4 else 176)) <= 12 and
                                abs(frame[offset+area//4] - (196 if y < h//4 else 96)) <= 12,
                                "Chroma plane mismatch")
        print(f"PASS HEVC {w}x{h} @{fps}, 3 frames, decoded luma and chroma", flush=True)


def launch_events(log):
    """Package-limited launch timeline from an isolated, freshly cleared log."""
    events = {}
    process = None
    for line in log.splitlines():
        fields = line.split(None, 5)
        if len(fields) != 6 or not re.fullmatch(r"\d+\.\d+", fields[0]):
            continue
        epoch, pid, _, _, tag, body = fields
        tag = tag.rstrip(":")
        key = None
        if tag == "ALHStartup" and pid == process:
            if body in ("application", "diagnostics", "preferences"):
                key = body
        elif LAUNCH_TARGET.search(body):
            if tag == "ActivityTaskManager" and body.startswith("START "):
                key = "start"
            elif tag == "am_proc_start":
                match = re.search(
                    r"\[\d+,(\d+),\d+," + re.escape(PKG) + r"(?:,|\])", body
                )
                if match:
                    process = match[1]
                    key = "process"
            elif tag in (
                "am_proc_bound",
                "wm_on_create_called",
                "wm_on_resume_called",
                "wm_activity_launch_time",
                "am_anr",
                "am_crash",
            ):
                key = {
                    "am_proc_bound": "bound",
                    "wm_on_create_called": "created",
                    "wm_on_resume_called": "resumed",
                    "wm_activity_launch_time": "displayed",
                    "am_anr": "ANR",
                    "am_crash": "crash",
                }[tag]
            elif tag == "ActivityTaskManager" and body.startswith("Displayed "):
                key = "displayed"
        if key:
            events.setdefault(key, round(float(epoch) * 1000))
    return events


def launch_summary(log):
    stamps = launch_events(log)
    if not stamps:
        return "no launch events"
    start = stamps.get("start", min(stamps.values()))
    return " ".join(f"{key}={value - start}ms" for key, value in stamps.items())


def start_cold(device):
    # This helper runs exclusively on an owned, read-only AVD. Old process
    # deaths and previous successful launches must not hide a later failure.
    device("shell", "logcat", "-b", "all", "-c")
    launch = ""
    try:
        launch = device("shell", "am", "start", "-W", "-S", "-n", PKG + "/.FlutterHome")
    finally:
        try:
            # Retain the system timeout as a failure even if a late frame arrives.
            time.sleep(2 if "Status: ok" in launch else 5)
            log = device(
                "shell",
                "logcat",
                "-b",
                "events",
                "-b",
                "system",
                "-b",
                "main",
                "-d",
                "-v",
                "epoch",
                "ActivityTaskManager:I",
                "am_proc_start:I",
                "am_proc_bound:I",
                "wm_on_create_called:I",
                "wm_on_resume_called:I",
                "wm_activity_launch_time:I",
                "ALHStartup:I",
                "am_anr:I",
                "am_crash:I",
                "*:S",
            )
            print("Android launch", launch_summary(log), flush=True)
            if "Status: ok" not in launch:
                memory = device("shell", "cat", "/proc/meminfo")
                print(
                    next(
                        (
                            line
                            for line in memory.splitlines()
                            if line.startswith("MemAvailable:")
                        ),
                        "",
                    )
                )
        except (RuntimeError, subprocess.TimeoutExpired) as exc:
            print("Launch diagnostics unavailable", type(exc).__name__)
            log = ""
    require("Status: ok" in launch, launch)
    require(
        not ({"crash", "ANR"} & launch_events(log).keys()), "Crash or ANR during launch"
    )
    print(
        next((s for s in launch.splitlines() if s.startswith("TotalTime:")), "Launched")
    )
    pid = device("shell", "pidof", PKG)
    require(pid.isdecimal(), "App exited before first screen")
    return pid


def smoke(apk, avd, port, media, starts=2, upgrade_from=None):
    with tempfile.TemporaryDirectory(prefix="alh-android-tests-") as temp:
        tmp = Path(temp)
        native(apk, tmp)
        with isolated_avd(avd, port) as device:
            remote = "/data/local/tmp/alh-" + uuid.uuid4().hex
            device("shell", "mkdir", remote)
            for file in ("libalhift.so", "libalhpix.so", "quality"):
                device("push", tmp / file, remote + "/" + file)
            device("shell", "chmod", "700", remote + "/quality")
            print(device("shell", f"cd {remote} && LD_LIBRARY_PATH=. ./quality"))
            if upgrade_from:
                # Only our verified read-only AVD overlay can reach this branch.
                if "package:" + PKG in device("shell", "pm", "list", "packages").splitlines():
                    require("Success" in device("uninstall", PKG), "Cannot prepare isolated upgrade")
                require("Success" in device("install", upgrade_from, timeout=180),
                        "Old APK installation failed")
                before = device("shell", "dumpsys", "package", PKG)
                previous = re.search(r"versionCode=(\d+)", before)
                require(previous is not None, "Previous version missing")
                start_cold(device)
                device("shell", "am", "force-stop", PKG)
            require(
                "Success" in device("install", "-r", apk, timeout=180),
                "Installation failed",
            )
            if upgrade_from:
                after = device("shell", "dumpsys", "package", PKG)
                current = re.search(r"versionCode=(\d+)", after)
                require(current and int(current[1]) > int(previous[1]), "APK version did not advance")
                start_cold(device)
                print("PASS in-place upgrade and cold start", previous[1], "->", current[1], flush=True)
            if media:
                # -read-only discards changes on exit but still inherits
                # previous preferences (e.g. JPG Q100) from the base AVD.
                # Only reset our app in this verified, disposable instance.
                require(
                    device("shell", "pm", "clear", PKG) == "Success",
                    "Cannot initialize the isolated media test profile",
                )
                print("PASS isolated media profile initialized", flush=True)
            device("shell", "input", "keyevent", "82")
            for turn in range(starts):
                pid = start_cold(device)

                def screen(home=False):
                    # am start -W can return while the launcher is still on top.
                    # Observe both transitions, keeping the same PID and ANR checks.
                    deadline = time.monotonic() + 12
                    path = remote + "/" + uuid.uuid4().hex + ".xml"
                    while True:
                        device("shell", "uiautomator", "dump", path)
                        xml = device("exec-out", "cat", path)
                        packages = set(re.findall(r'package="([^"]+)"', xml))
                        if home and packages and PKG not in packages:
                            return
                        if not home and PKG in packages and any(
                            s in xml for s in ["使用协议", "视频补帧", "图片放大", "更新详情"]
                        ):
                            return
                        require(time.monotonic() < deadline,
                                f"Screen timeout home={home}, packages={sorted(packages)}")
                        time.sleep(0.25)

                screen()
                device("shell", "input", "keyevent", "KEYCODE_HOME")
                screen(home=True)
                resume = device(
                    "shell", "am", "start", "-W", "-n", PKG + "/.FlutterHome"
                )
                require("Status: ok" in resume, resume)
                screen()
                require(
                    device("shell", "pidof", PKG) == pid, "Process replaced on resume"
                )
                log = device("shell", "logcat", "-d", "--pid=" + pid)
                require(
                    not re.search(
                        r"FATAL EXCEPTION|Fatal signal|ANR in com\.alhhh\.alhpro|E flutter .*Unhandled Exception",
                        log,
                    ),
                    "Crash marker in run log",
                )
                print("PASS cold start, Flutter screen and resume", turn + 1)
            if media:
                from media_smoke import run_media

                hevc_geometry(apk, tmp, device, remote)
                run_media(device, command, tmp, remote)
                require(
                    device("shell", "pidof", PKG) == pid,
                    "App restarted during media tests",
                )


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("apk", type=Path)
    parser.add_argument(
        "--avd", help="Boot a new isolated x86_64 AVD, never use a connected phone"
    )
    parser.add_argument("--port", type=int, default=5588)
    parser.add_argument("--upgrade-from", type=Path, help="Previous official APK for an isolated install -r check")
    parser.add_argument(
        "--media",
        action="store_true",
        help="Exercise all four media tools and both blur algorithms in the test profile",
    )
    parser.add_argument(
        "--cert",
        help="Expected public signer certificate SHA-256 from an earlier release",
    )
    parser.add_argument(
        "--starts",
        type=int,
        choices=range(1, 21),
        help="Cold launches and resumes, default 2",
    )
    args = parser.parse_args()
    if args.starts and not args.avd:
        parser.error("--starts requires --avd")
    if args.media and not args.avd:
        parser.error("--media requires --avd")
    if args.upgrade_from:
        if not args.avd or not args.cert:
            parser.error("--upgrade-from requires --avd and --cert")
        build = newest(SDK / "build-tools", "apksigner.bat")
        old_signer = command(build / "apksigner.bat", "verify", "--print-certs", args.upgrade_from)
        old_info = command(build / "aapt.exe", "dump", "badging", args.upgrade_from)
        require(f"package: name='{PKG}'" in old_info and
                "certificate sha-256 digest: " + args.cert.replace(":", "").lower() in old_signer.lower(),
                "Previous APK package or signer mismatch")
    inspect(args.apk, args.cert)
    if args.avd:
        smoke(args.apk, args.avd, args.port, args.media, args.starts or 2, args.upgrade_from)
