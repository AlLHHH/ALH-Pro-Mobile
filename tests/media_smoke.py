"""UI-driven image and video tests for the disposable AVD created by android_checks."""

import hashlib
import json
import math
import os
from pathlib import Path
import re
import struct
import time
import uuid
import xml.etree.ElementTree as ET


def check_gallery_video(device, name, out, shape):
    """Query the public video collection and read the published URI as a different UID."""
    collection = "content://media/external/video/media"
    columns = "_id:_display_name:mime_type:width:height:duration:is_pending:_size"
    rows = device("shell", f"content query --uri {collection} --projection {columns}")
    matches = [line for line in rows.splitlines() if f"_display_name={name}," in line]
    if len(matches) != 1:
        raise RuntimeError(f"Expected one indexed movie for {name}, got {len(matches)}")
    row = dict(re.findall(r"(\w+)=([^,]+)", matches[0]))
    if (row["mime_type"] != "video/mp4" or row["is_pending"] != "0"
            or int(row["_size"]) != out.stat().st_size or int(row["duration"]) <= 0
            or (int(row["width"]), int(row["height"])) != shape):
        raise RuntimeError(f"Incomplete gallery video: {row}")
    uri = collection + "/" + str(int(row["_id"]))
    digest = device("shell", f"content read --uri {uri} | sha256sum").split()[0]
    if digest != hashlib.sha256(out.read_bytes()).hexdigest():
        raise RuntimeError("Published video URI did not return the exported MP4")
    print("PASS MediaStore video row and content URI", shape, row["duration"], "ms", flush=True)


def check_aac_copy(command, source, out):
    """Compare the compressed audio, allowing for optional negative-time priming."""
    def packets(path):
        probe = command("ffprobe", "-v", "error", "-select_streams", "a:0",
                        "-show_packets", "-show_data_hash", "sha256",
                        "-show_entries", "packet=pts_time,data_hash", "-of", "json", path)
        return [p["data_hash"] for p in json.loads(probe)["packets"]
                if float(p["pts_time"]) >= 0]

    original = packets(source)
    if not original or packets(out) != original:
        raise RuntimeError("Compatible AAC was changed or dropped during export")
    print("PASS bit-exact AAC copy,", len(original), "presentation packets", flush=True)


def check_pcm_tones(command, tmp, out, audio):
    """A valid AAC header alone can't detect swapped sample bytes or lost stereo."""
    if int(audio["sample_rate"]) != 48000 or int(audio["channels"]) != 2:
        raise RuntimeError("PCM sample rate or channels changed")
    decoded = tmp / "decoded.s16le"
    command("ffmpeg", "-y", "-v", "error", "-xerror", "-i", out, "-map", "0:a:0",
            "-f", "s16le", decoded)
    samples = list(struct.iter_unpack("<hh", decoded.read_bytes()))
    if not 47900 <= len(samples) <= 49024:
        raise RuntimeError("PCM to AAC decoded length mismatch")
    # A half-second window keeps sine and cosine orthogonal at integer Hz
    # and excludes AAC encoder priming and padding.
    for channel, (hz, level) in enumerate(((437, .33), (893, .21))):
        signal = [s[channel] / 32768 for s in samples[12000:36000]]
        step = 2 * math.pi * hz / 48000
        c = sum(x * math.cos(i * step) for i, x in enumerate(signal))
        s = sum(x * math.sin(i * step) for i, x in enumerate(signal))
        magnitude = 2 * math.hypot(c, s) / len(signal)
        power = sum(x*x for x in signal) / len(signal)
        tone = magnitude**2 / 2
        if abs(magnitude - level) > .03 or power - tone > .001 * tone:
            raise RuntimeError(f"Distorted PCM channel {channel}: {hz} Hz, amplitude={magnitude}, power={power}")
        # A clean middle alone can hide two silent AAC packets and a cut tail.
        for start in (800, 46900):
            edge = [s[channel] / 32768 for s in samples[start:start+960]]
            rms = math.sqrt(sum(x*x for x in edge) / len(edge))
            if abs(rms - level / math.sqrt(2)) > .03:
                raise RuntimeError(f"PCM channel {channel} missing or noisy at sample {start}: rms={rms}")
    print("PASS MOV 24-bit PCM to AAC, stereo frequency, level, residual, onset and tail", flush=True)


def run_media(device, command, tmp, remote):
    width, height = map(
        int, re.findall(r"(\d+)x(\d+)", device("shell", "wm", "size"))[-1]
    )
    name = "qa" + uuid.uuid4().hex[:6]
    png = tmp / (name + ".png")
    portrait = tmp / ("qt" + name[2:] + ".png")
    clip = tmp / (name + ".mp4")
    command(
        "ffmpeg",
        "-v",
        "error",
        "-f",
        "lavfi",
        "-i",
        # Odd input axes, panorama with a real output beyond the old 4096 cap.
        "testsrc=size=2111x63:rate=1",
        "-frames:v",
        "1",
        png,
    )
    command("ffmpeg", "-v", "error", "-i", png, "-vf", "transpose=clock", portrait)
    command(
        "ffmpeg",
        "-v",
        "error",
        "-f",
        "lavfi",
        "-i",
        "testsrc2=size=192x128:rate=12:duration=1",
        "-f",
        "lavfi",
        "-i",
        "sine=frequency=480:sample_rate=48000:duration=1",
        "-c:v",
        "libx264",
        "-pix_fmt",
        "yuv420p",
        "-c:a",
        "aac",
        clip,
    )
    # Six distinct drawings, repeated twice each. Constant-QP intra frames
    # make the repeated decoded pictures identical without relying on B-frames.
    cadence = tmp / (name + "pairs.mov")
    command("ffmpeg", "-v", "error", "-i", clip, "-f", "lavfi", "-i",
            "aevalsrc=0.33*sin(2*PI*437*t)|0.21*sin(2*PI*893*t):s=48000:d=1",
            "-map", "0:v", "-map", "1:a",
            "-vf", "select=not(mod(n\\,2)),fps=12", "-c:v", "libx264",
            "-g", "1", "-qp", "16", "-c:a", "pcm_s24le", cadence)
    # A textured square moves eight pixels per frame over two shots.
    # The fixed bars must not move or bleed into the inverted second shot.
    motion = tmp / (name + "blur.mp4")
    raw = tmp / "motion.yuv"
    with raw.open("wb") as frames:
        for i in range(12):
            x = 24 + i * 8
            plane = bytearray([28] * (192 * 128))
            for y in range(12, 24):
                for j in range(16, 176, 8):
                    plane[y * 192 + j:y * 192 + j + 4] = bytes([220] * 4)
            for y in range(44, 92):
                for j in range(40):
                    plane[y * 192 + x + j] = 220 - (32 if (j // 5 + y // 5) % 2 else 0)
            frames.write(plane if i < 6 else bytes(248 - v for v in plane))
            frames.write(bytes([128]) * (192 * 128 // 2))
    command("ffmpeg", "-v", "error", "-f", "rawvideo", "-pix_fmt", "yuv420p",
            "-s", "192x128", "-r", "12", "-i", raw, "-i", clip,
            "-map", "0:v", "-map", "1:a", "-c:v", "libx264", "-crf", "10",
            "-c:a", "copy", motion)
    for source in [png, portrait, clip, cadence, motion]:
        target = "/sdcard/Download/" + source.name
        device("push", source, target)
        device(
            "shell",
            "am",
            "broadcast",
            "-a",
            "android.intent.action.MEDIA_SCANNER_SCAN_FILE",
            "-d",
            "file://" + target,
        )
    device(
        "shell",
        "pm",
        "grant",
        "com.alhhh.alhpro",
        "android.permission.POST_NOTIFICATIONS",
    )

    def snapshot():
        # Busy transitions can return "null root node" with exit code zero
        # and no file. Never reuse an old UI tree when retrying the dump.
        for attempt in range(3):
            xml = remote + "/" + uuid.uuid4().hex + ".xml"
            diagnostic = device("shell", "uiautomator", "dump", xml, timeout=25)
            content = device("exec-out", "cat", xml)
            try:
                root = ET.fromstring(content)
                break
            except ET.ParseError:
                if attempt == 2:
                    raise RuntimeError("UI dump failed: " + diagnostic[:200] + " " + content[:100])
                time.sleep(0.5)
        return [
            (node.get("content-desc") or node.get("text") or "", node)
            for node in root.iter("node")
        ]

    def find(nodes, label, exact=False):
        hits = [
            node
            for text, node in nodes
            if (text == label if exact else text.startswith(label))
        ]
        return hits[-1] if hits else None

    def tap(node):
        x, y, r, b = map(int, re.findall(r"\d+", node.get("bounds")))
        device("shell", "input", "tap", str((x + r) // 2), str((y + b) // 2))
        time.sleep(0.45)

    def seek(label, scroll=False, attempts=5, exact=False, above_dock=False, fine=False):
        for i in range(attempts):
            nodes = snapshot()
            node = find(nodes, label, exact)
            if node is not None and above_dock:
                dock = find(nodes, "设置", exact=True)
                if dock is None:
                    raise RuntimeError("Missing dock while locating start button")
                top = int(re.findall(r"\d+", dock.get("bounds"))[1])
                bottom = int(re.findall(r"\d+", node.get("bounds"))[3])
                if bottom >= top:
                    node = None
            if node is not None:
                return node
            if scroll:
                device(
                    "shell",
                    "input",
                    "swipe",
                    str(width // 2),
                    str(height * (67 if fine else 78) // 100),
                    str(width // 2),
                    str(height * (47 if fine else 22) // 100),
                    "660" if fine else "300",
                )
            time.sleep(0.4)
        print("Visible controls:", [s[:48] for s, _ in nodes if s], flush=True)
        raise RuntimeError("UI control unavailable: " + label)

    # The activity can be resumed while Flutter is still building its
    # accessibility tree. Do not assume a missing agreement means consent.
    def wait_for_home(allow_agreement):
        for _ in range(12):
            nodes = snapshot()
            if allow_agreement and find(nodes, "使用协议") is not None:
                return nodes
            if find(nodes, "更新详情") is not None and find(nodes, "知道了") is not None:
                return nodes
            if find(nodes, "设置", exact=True) is not None:
                return nodes
            time.sleep(0.75)
        raise RuntimeError("No agreement, release notes or main navigation")

    nodes = wait_for_home(allow_agreement=True)
    if find(nodes, "使用协议") is not None:
        # Exercise only the test profile's first-run flow with online checks disabled.
        # A cold software-rendered AVD can miss most of a fling while the
        # agreement is first laid out. Keep scrolling to the actual control.
        seek("我已阅读并同意", scroll=True, attempts=18)
        switch = seek("启动时自动检查更新")
        if switch.get("checked") == "true":
            tap(switch)
        if seek("启动时自动检查更新").get("checked") != "false":
            raise RuntimeError("Automatic update switch is still enabled")
        tap(seek("我已阅读并同意"))
        nodes = wait_for_home(allow_agreement=False)
    def outputs():
        paths = device(
            "shell", "find /sdcard/Pictures /sdcard/Movies -type f -name 'ALHPro_*'"
        )
        return set(paths.splitlines())

    batches, prompted = 0, False
    screenshots = os.environ.get("ALH_TEST_SCREENSHOTS")

    def screenshot(name):
        if screenshots:
            target = remote + "/" + name + ".png"
            device("shell", "screencap", "-p", target)
            device("pull", target, Path(screenshots) / (name + ".png"))

    if find(nodes, "更新详情") is not None and find(nodes, "知道了") is not None:
        screenshot("release-notes")
        tap(find(nodes, "知道了"))
    seek("设置", exact=True, attempts=10)

    def reset_backend(expected, capture):
        # The long media-picker fling can skip this row entirely.
        for _ in range(6):
            nodes = snapshot()
            reset = find(nodes, "重置推理测速缓存")
            dock = find(nodes, "设置", exact=True)
            if reset is not None and dock is not None:
                bottom = int(re.findall(r"\d+", reset.get("bounds"))[3])
                dock_top = int(re.findall(r"\d+", dock.get("bounds"))[1])
                if bottom < dock_top:
                    break
            device("shell", "input", "swipe", str(width // 2), str(height * 68 // 100),
                   str(width // 2), str(height * 45 // 100), "740")
            time.sleep(0.35)
        else:
            raise RuntimeError("Could not reveal backend cache reset above the dock")
        # Flutter merges non-interactive hardware labels into a multiline node.
        if not any("NPU: " + expected in text for text, _ in nodes):
            raise RuntimeError("Unexpected NPU status before reset, expected " + expected)
        if expected != "未检测":
            screenshot("settings-after-job")
        tap(reset)
        tap(seek("重置", exact=True))
        if not any("NPU: 未检测" in text for text, _ in snapshot()):
            raise RuntimeError("An idle device must not report NPU as unavailable or probing")
        screenshot(capture)

    # Settings used to load ncnn twice and query vendor NPU/Vulkan drivers
    # just to display the summary. Exercise this before any legitimate job.
    package = "com.alhhh.alhpro"
    pid = device("shell", "pidof", package)
    for visit in range(3):
        tap(seek("设置", exact=True))
        if visit == 0:
            seek("主题和样式")
            time.sleep(1)
            screenshot("settings-before-job")
        elif visit == 1:
            device("shell", "input", "keyevent", "KEYCODE_HOME")
            time.sleep(1)
            device("shell", "am", "start", "-W", "-n", package + "/.FlutterHome")
            seek("主题和样式")
        else:
            reset_backend("未检测", "settings-after-reset")
        if device("shell", "pidof", package) != pid:
            raise RuntimeError("Settings restarted the app")
        log = device("shell", "logcat", "-d", "--pid=" + pid, "-s", "ALHPro:D")
        if re.search(r"原生库 (?:ncnn|alhnpu):|NPU 未启用:|NPU: ", log):
            raise RuntimeError("Settings loaded inference drivers before any job")
        tap(seek("图片放大", exact=True))
        seek("选择图片")
    print("PASS three Settings visits, resume and cache reset, no inference probe or restart", flush=True)

    def start_batch(count):
        nonlocal batches, prompted
        before = outputs()
        tap(seek("开始处理", scroll=True, attempts=8, above_dock=True))
        deadline = time.monotonic() + 150
        while time.monotonic() < deadline:
            nodes = snapshot()
            if (
                find(nodes, "选择图片") is not None
                or find(nodes, "选择视频") is not None
            ):
                raise RuntimeError("Lost selected media while waiting for the batch")
            if find(nodes, "处理结果") is not None:
                if find(nodes, f"完成 {count} 个，失败 0 个") is None:
                    raise RuntimeError(f"Batch did not report {count} successful items")
                tap(find(nodes, "知道了"))
                batches += 1
                nodes = snapshot()
                later = find(nodes, "下次再说", exact=True)
                if later is not None:
                    support = find(nodes, "支持开发者", exact=True)
                    if prompted or batches % 3 or support is None or find(nodes, "不再提醒") is not None:
                        raise RuntimeError("Invalid support reminder schedule or actions")
                    if int(re.findall(r"\d+", later.get("bounds"))[0]) >= int(re.findall(r"\d+", support.get("bounds"))[0]):
                        raise RuntimeError("Reversed support actions")
                    prompted = True
                    screenshot("support")
                    tap(support)
                    options = snapshot()
                    if find(options, "前往爱发电") is None or find(options, "保存赞赏码") is None:
                        raise RuntimeError("Missing support options")
                    screenshot("support-options")
                    tap(find(options, "查看完整赞赏码"))
                    seek("赞赏码", exact=True)
                    time.sleep(5.3)
                    # Both the full-screen modal barrier and close button have
                    # the accessibility label 关闭. Pop exactly one route at a time.
                    device("shell", "input", "keyevent", "KEYCODE_BACK")
                    time.sleep(0.5)
                    seek("查看完整赞赏码")
                    device("shell", "input", "keyevent", "KEYCODE_BACK")
                    time.sleep(0.5)
                    seek("设置", exact=True)
                    print(f"PASS sponsor dialog after batch {batches}, opened full QR for 5s", flush=True)
                break
            time.sleep(1)
        else:
            raise RuntimeError("Timed out waiting for a batch result")
        created = outputs() - before
        if len(created) != count:
            raise RuntimeError(f"Expected {count} published items, got {len(created)}")
        return created

    def export(source, page=None, algorithm=None, reuse=False, direction="前后", enhance=False, dedup=False, alh=False):
        print("Testing", page or "图片放大", algorithm or "", direction if algorithm else "", flush=True)
        if reuse:
            device("shell", "input", "swipe", str(width // 2), str(height // 4),
                   str(width // 2), str(height * 9 // 10), "300")
            time.sleep(0.6)
        elif page:
            tap(seek(page, exact=True))
        picture = source.suffix == ".png"
        if source == portrait:
            # The photo tab retains the last selection and scroll offset.
            device("shell", "input", "swipe", str(width // 2), str(height // 4),
                   str(width // 2), str(height * 9 // 10), "300")
            time.sleep(.6)
            if find(snapshot(), "选择图片") is None:
                tap(seek("清空", exact=True))
        label = "选择图片" if picture else "选择视频"
        # Use the first (2x) scale, independent of the restored tab settings.
        tap(seek(algorithm or "2×", exact=True))
        if algorithm:
            tap(seek(direction, exact=True))
            if not reuse:
                screenshot("motion-blur")
        if not reuse:
            tap(seek(label))
            tap(seek(source.name, scroll=True, attempts=8))
        time.sleep(0.8)
        if alh:
            tap(seek("ALH Frame", exact=True, scroll=True, above_dock=True, fine=True))
            tap(seek("标准", exact=True, scroll=True, above_dock=True, fine=True))
            screenshot("alh-frame")
        if dedup:
            # A fling from the scale row to the export button can skip this
            # entire panel. Advance by less than one viewport at a time.
            toggle = seek("去重复帧", exact=True, scroll=True, above_dock=True, fine=True, attempts=8)
            if toggle.get("checked") != "true":
                tap(toggle)
            seek("智能检测", scroll=True, above_dock=True, fine=True)
        if enhance:
            tap(seek("画面增强", scroll=True, above_dock=True, fine=True, attempts=8))
            left, cy, right = adjustment_slider()
            device("shell", "input", "tap", str((left+right)//2), str(cy))
            if any("降噪" in label.splitlines() for label, _ in snapshot()):
                raise RuntimeError("Video enhancement still exposes denoising")
            screenshot("upscale-enhanced")
        strict_avc = not picture and os.environ.get("ALH_TEST_SHARE_AVC") == "1"
        if strict_avc and not reuse:
            tap(seek("H.264", exact=True, scroll=True, above_dock=True, fine=True, attempts=14))
        expect_flow = alh or algorithm == "高质量 (ALH)"
        if expect_flow:
            device("shell", "logcat", "-c")
        created = start_batch(1)
        out = tmp / ("result.png" if picture else "result.mp4")
        published = created.pop()
        device("pull", published, out)
        data = json.loads(
            command(
                "ffprobe",
                "-v",
                "error",
                "-count_frames",
                "-show_streams",
                "-of",
                "json",
                out,
            )
        )
        video = [s for s in data["streams"] if s["codec_type"] == "video"]
        audio = [s for s in data["streams"] if s["codec_type"] == "audio"]
        if len(video) != 1:
            raise RuntimeError("Video stream missing or duplicated")
        v = video[0]
        if picture and v["codec_name"] != "png":
            raise RuntimeError("Expected a PNG from the default profile, got " + v["codec_name"])
        shape = v["width"], v["height"]
        expected_shape = {png: (4222, 126), portrait: (126, 4222)}.get(
            source, (384, 256) if page == "视频超分" else (192, 128)
        )
        expected_frames = 1 if picture else (24 if page == "视频补帧" else 12)
        if shape != expected_shape or int(v["nb_read_frames"]) != expected_frames:
            raise RuntimeError(
                f'Unexpected {page or "photo"} size or frame count: {shape}, {v["nb_read_frames"]}'
            )
        log = device("shell", "logcat", "-d", "-s", "ALHPro:D")
        if page == "运动模糊":
            samples = re.search(r"GPU 已采样 (\d+) 次", log)
            gpu = os.environ.get("ALH_TEST_MOTION_GPU") == "1" and algorithm == "高质量 (ALH)"
            diagnostics = [line for line in log.splitlines() if "运动模糊 · GPU" in line]
            if gpu:
                if ("逐字节校验通过" not in log or "GPU 轨迹采样回退" in log
                        or not samples or int(samples[1]) == 0):
                    raise RuntimeError("Expected real GPU trajectory dispatches: " + str(diagnostics))
                print("PASS", *diagnostics, sep="\n", flush=True)
            elif diagnostics:
                raise RuntimeError("Unexpected GPU activation: " + str(diagnostics))
            if algorithm == "高质量 (ALH)":
                if "已启用中间帧亮度采样" not in log:
                    raise RuntimeError("Motion probes did not use the luma-only entry point")
                if not gpu:
                    cpu = re.search(r"原生 CPU 采样 (\d+) 次", log)
                    if not cpu or int(cpu[1]) == 0:
                        raise RuntimeError("Missing native CPU trajectory samples")
                    print("PASS", cpu[0], flush=True)
                work = re.search(r"运动模糊 · (\d+) 对 · ALH 实算 (\d+) 张，省去 (\d+) 张", log)
                if not work:
                    raise RuntimeError("Missing ALH exposure accounting")
                pairs, rendered, saved = map(int, work.groups())
                if pairs <= 0 or rendered != pairs * (2 if direction == "前后" else 1) or saved != 2*pairs:
                    raise RuntimeError("Unexpected 50% shutter work: " + work[0])
                print("PASS", work[0], flush=True)
        if expect_flow:
            marker = "ALH Frame alhift-5.1+g38c6908e+abi2 · 标准"
            if marker not in log or "切换至 RIFE" in log or "ALH Frame 初始化失败" in log:
                raise RuntimeError("ALH Frame v22 was not active for this export: " +
                                   str([line for line in log.splitlines() if "ALH Frame" in line][-5:]))
            print("PASS", marker, page, flush=True)
        if dedup:
            if not re.search(r"\[去重\] 输入 12 帧 · 去除 5 帧", log):
                raise RuntimeError("Unexpected on-twos result: " + str(
                    [line for line in log.splitlines() if "去重" in line][-4:]))
            print("PASS smart dedup: 12 sources, 7 anchors including tail, 24 outputs", flush=True)
        if page == "视频超分":
            plane = tmp / ("enhanced.y" if enhance else "standard.y")
            command("ffmpeg", "-v", "error", "-i", out, "-vf", "extractplanes=y",
                    "-f", "rawvideo", plane)
            if enhance:
                if not re.search(r"超分画面增强 · 自适应锐化 [1-9]\d*%\s*$", log, re.MULTILINE):
                    raise RuntimeError("Missing video enhancement in encoder log")
                before = (tmp / "standard.y").read_bytes()
                after = plane.read_bytes()
                if len(before) != len(after) or before == after:
                    raise RuntimeError("Video enhancement had no visible effect or changed frame count")
                print("PASS enhanced export differs from default at matching size and length", flush=True)
        for line in log.splitlines():
            if "[画面校验]" in line or "[图片分条]" in line:
                if f"{shape[0]}×{shape[1]}" in line:
                    print(line, flush=True)
        if source == portrait and "[图片分条] 保存完成 126×4222" not in log:
            raise RuntimeError("The portrait job did not use the rolling PNG writer")
        if not picture:
            check_gallery_video(device, Path(published).name, out, shape)
            if strict_avc and (v["codec_name"] != "h264" or v["codec_tag_string"] != "avc1"
                               or v["pix_fmt"] != "yuv420p" or "[编码] 已启用 H.264" not in log):
                raise RuntimeError("Explicit H.264 did not deliver an AVC MP4")
            if f"成片第 2 帧通过，{shape[0]}×{shape[1]}" not in log:
                raise RuntimeError("The emulator did not verify the second encoded frame")
            if (
                len(audio) != 1
                or audio[0]["codec_name"] != "aac"
                or abs(float(v["duration"]) - 1) > 0.05
                or abs(float(audio[0]["duration"]) - 1) > 0.05
            ):
                raise RuntimeError("Video/audio duration mismatch")
            if source == cadence:
                check_pcm_tones(command, tmp, out, audio[0])
            else:
                check_aac_copy(command, source, out)
            pts = json.loads(
                command(
                    "ffprobe",
                    "-v",
                    "error",
                    "-select_streams",
                    "v:0",
                    "-show_frames",
                    "-show_entries",
                    "frame=best_effort_timestamp_time",
                    "-of",
                    "json",
                    out,
                )
            )["frames"]
            times = [float(f["best_effort_timestamp_time"]) for f in pts]
            if len(times) != expected_frames or any(
                abs(t - i / expected_frames) > 0.002 for i, t in enumerate(times)
            ):
                raise RuntimeError("PTS gap, repeat or drift")
        if algorithm:
            planes = tmp / "decoded.yuv"
            command("ffmpeg", "-y", "-v", "error", "-i", out, "-pix_fmt", "yuv420p",
                    "-f", "rawvideo", planes)
            values = planes.read_bytes()
            ref = raw.read_bytes()
            errors, front, back = [], [], []
            for n in range(12):
                base = n * 192 * 128 * 3 // 2
                def delta(x, y):
                    i = base + 192 * y + x
                    return abs(values[i] - ref[i])
                # A hard cut would contaminate the entire background.
                still = sum(delta(x, y) for y in range(8, 32) for x in range(192))
                if still / (24 * 192) > 5:
                    raise RuntimeError(f"Static detail or cut changed on frame {n}")
                if n not in (0, 5, 6, 11):
                    x = 24 + n * 8
                    front.extend(delta(x + 40, y) for y in range(48, 88))
                    back.extend(delta(x - 1, y) for y in range(48, 88))
                    errors.extend(delta(x + dx, y) for dx in (-1, 0, 39, 40)
                                  for y in range(48, 88))
            edge_change = sum(errors) / len(errors)
            if edge_change < 6:
                raise RuntimeError(f"{algorithm} produced no blur on moving edges: {edge_change}")
            f, b = sum(front) / len(front), sum(back) / len(back)
            if ((direction == "向前" and f < b + 6) or
                    (direction == "向后" and b < f + 6) or
                    (direction == "前后" and min(f, b) < 6)):
                raise RuntimeError(f"Wrong trail {algorithm} {direction} front={f:.1f} back={b:.1f}")
            print(f"PASS {algorithm} {direction} front={f:.1f} back={b:.1f}, static bars and cut", flush=True)
        # Dedup may replace held frames with interpolation. Compare every
        # real drawing and the forced tail at their exact input timestamps.
        def samples(path, interpolated=False):
            raw = tmp / (path.stem + ".rgb")
            select = "select=not(mod(n\\,2))," if interpolated else ""
            if dedup:
                step, tail = (4, 22) if interpolated else (2, 11)
                select = f"select=not(mod(n\\,{step}))+eq(n\\,{tail}),"
            command("ffmpeg", "-y", "-v", "error", "-xerror", "-i", path,
                    "-vf", select + "scale=64:64:flags=area", "-fps_mode", "passthrough",
                    "-pix_fmt", "rgb24", "-f", "rawvideo", raw)
            return raw.read_bytes()

        reference = samples(source)
        actual = samples(out, page == "视频补帧")
        step = 64 * 64 * 3
        if len(reference) != len(actual) or not reference:
            raise RuntimeError("Unexpected decoded RGB length")
        worst = max(
            sum(abs(a-b) for a,b in zip(reference[i:i+step], actual[i:i+step])) / step
            for i in range(0, len(reference), step)
        )
        if worst > 24:
            raise RuntimeError(f"Large visual mismatch in {shape}: RGB MAE {worst:.2f}")
        print(f"PASS RGB comparison, worst frame MAE {worst:.2f}", flush=True)
        # Fully decode the result; metadata alone cannot detect a corrupt tail.
        command("ffmpeg", "-v", "error", "-xerror", "-i", out, "-f", "null", "-")
        print(
            "PASS",
            page or "图片放大",
            shape,
            expected_frames,
            "frames",
            len(audio),
            "audio tracks",
            flush=True,
        )

    def scroll_to_top():
        device("shell", "input", "swipe", str(width//2), str(height//4),
               str(width//2), str(height*4//5), "240")
        time.sleep(0.6)

    def adjustment_slider():
        # These tests keep exactly one slider visible on the current page.
        for _ in range(4):
            nodes = snapshot()
            for _, node in nodes:
                if node.get("class") == "android.widget.SeekBar":
                    left, top, right, bottom = map(int, re.findall(r"\d+", node.get("bounds")))
                    if height*.14 < top < bottom < height*.85:
                        return left, (top + bottom)//2, right
            device("shell", "input", "swipe", str(width//3), str(height*7//10),
                   str(width//3), str(height*45//100), "360")
            time.sleep(0.5)
        raise RuntimeError("Adjustment slider unavailable")

    def jpeg_check(quality, count):
        # Reuse the current selection so only the output setting changes.
        scroll_to_top()
        if quality == 92:
            tap(seek("JPG", exact=True, scroll=True, above_dock=True))
        elif count == 2:
            tap(seek("继续添加"))
            tap(seek(png.name))
            time.sleep(0.8)
        left, cy, right = adjustment_slider()
        if quality != 92:
            x = left + 4 if quality == 1 else right - 4
            device("shell", "input", "tap", str(x), str(cy))
            time.sleep(0.5)
        expected = {(126, 4222)}
        if count == 2:
            expected.add((4222, 126))
        for i, path in enumerate(sorted(start_batch(count))):
            if not path.lower().endswith((".jpg", ".jpeg")):
                raise RuntimeError(f"JPEG job published {path}")
            dest = tmp / f"jpg-{quality}-{i}.jpg"
            device("pull", path, dest)
            raw = dest.read_bytes()
            # Inspect the actual JPEG luminance quantizer, independent of UI
            # status and file size. Q1, Q92 and Q100 map to 255, 3 and 1.
            marker = raw.find(b"\xff\xdb")
            if not raw.startswith(b"\xff\xd8") or marker < 0 or raw[marker+4] != 0:
                raise RuntimeError("Missing 8-bit luminance quantization table")
            table = raw[marker+5:marker+69]
            if table[0] != {1: 255, 92: 3, 100: 1}[quality] or (quality == 100 and max(table) != 1):
                raise RuntimeError(f"Wrong JPEG compression for quality {quality}: {list(table[:8])}")
            dimensions = command("ffprobe", "-v", "error", "-select_streams", "v:0",
                                 "-show_entries", "stream=width,height", "-of", "csv=p=0", dest)
            shape = tuple(map(int, dimensions.split(",")))
            if shape not in expected:
                raise RuntimeError(f"Unexpected JPEG dimensions {shape}")
            expected.remove(shape)
            command("ffmpeg", "-v", "error", "-xerror", "-i", dest, "-f", "null", "-")
            print(f"PASS JPG Q{quality} {shape} quantizer={table[0]} bytes={len(raw)}", flush=True)
        if expected:
            raise RuntimeError(f"Missing JPEG exports: {expected}")

    export(png)
    export(cadence, "视频补帧")
    export(cadence, "视频补帧", reuse=True, dedup=True)
    export(cadence, "视频补帧", reuse=True, alh=True, dedup=True)
    export(clip, "视频超分")
    export(clip, "视频超分", reuse=True, enhance=True)
    export(portrait, "图片放大")
    jpeg_check(92, 1)
    jpeg_check(1, 1)
    jpeg_check(100, 2)
    # The auto batch has now probed the x86_64 emulator, which lacks hardware
    # NPU support. Clearing a completed result must not start another probe.
    tap(seek("设置", exact=True))
    time.sleep(1)
    reset_backend("不可用", "settings-cleared-after-job")
    if device("shell", "pidof", package) != pid:
        raise RuntimeError("Settings restarted the app after processing")
    print("PASS NPU untested -> unavailable after auto batch -> untested after reset", flush=True)
    if os.environ.get("ALH_TEST_MOTION_GPU") == "1":
        tap(seek("GPU", exact=True, above_dock=True))
    first = True
    for algorithm in ("快速", "高质量 (ALH)"):
        for direction in ("前后", "向前", "向后"):
            export(motion, "运动模糊", algorithm, reuse=not first, direction=direction)
            first = False
