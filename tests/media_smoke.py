"""UI-driven image and video tests for the disposable AVD created by android_checks."""

import json
import re
import time
import uuid
import xml.etree.ElementTree as ET


def run_media(device, command, tmp, remote):
    width, height = map(
        int, re.findall(r"(\d+)x(\d+)", device("shell", "wm", "size"))[-1]
    )
    name = "qa" + uuid.uuid4().hex[:6]
    png = tmp / (name + ".png")
    clip = tmp / (name + ".mp4")
    command(
        "ffmpeg",
        "-v",
        "error",
        "-f",
        "lavfi",
        "-i",
        "testsrc=size=192x128:rate=1",
        "-frames:v",
        "1",
        png,
    )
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
    for source in [png, clip]:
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
        xml = remote + "/" + uuid.uuid4().hex + ".xml"
        device("shell", "uiautomator", "dump", xml, timeout=25)
        root = ET.fromstring(device("exec-out", "cat", xml))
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

    def seek(label, scroll=False, attempts=5, exact=False, above_dock=False):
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
                    str(height * 78 // 100),
                    str(width // 2),
                    str(height * 22 // 100),
                    "300",
                )
            time.sleep(0.4)
        raise RuntimeError("UI control unavailable: " + label)

    nodes = snapshot()
    if find(nodes, "使用协议") is not None:
        # Exercise only the test profile's first-run flow with online checks disabled.
        seek("我已阅读并同意", scroll=True, attempts=8)
        switch = seek("启动时自动检查更新")
        if switch.get("checked") == "true":
            tap(switch)
        if seek("启动时自动检查更新").get("checked") != "false":
            raise RuntimeError("Automatic update switch is still enabled")
        tap(seek("我已阅读并同意"))
        time.sleep(1)
    nodes = snapshot()
    if find(nodes, "更新详情") is not None and find(nodes, "知道了") is not None:
        tap(find(nodes, "知道了"))

    def outputs():
        paths = device(
            "shell", "find /sdcard/Pictures /sdcard/Movies -type f -name 'ALHPro_*'"
        )
        return set(paths.splitlines())

    def export(source, page=None):
        print("Testing", page or "图片放大", flush=True)
        if page:
            tap(seek(page, exact=True))
        picture = source == png
        label = "选择图片" if picture else "选择视频"
        # Use the first (2x) scale, independent of the restored tab settings.
        tap(seek("2×", exact=True))
        tap(seek(label))
        tap(seek(source.name))
        time.sleep(0.8)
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
                if find(nodes, "完成 1 个，失败 0 个") is None:
                    raise RuntimeError("Batch did not report one successful item")
                tap(find(nodes, "知道了"))
                break
            time.sleep(1)
        else:
            raise RuntimeError("Timed out waiting for a batch result")
        created = outputs() - before
        if len(created) != 1:
            raise RuntimeError(f"Expected one published item, got {len(created)}")
        out = tmp / ("result" + source.suffix)
        device("pull", created.pop(), out)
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
        shape = v["width"], v["height"]
        expected_shape = (384, 256) if picture or page == "视频超分" else (192, 128)
        expected_frames = 1 if picture else (24 if page == "视频补帧" else 12)
        if shape != expected_shape or int(v["nb_read_frames"]) != expected_frames:
            raise RuntimeError(
                f'Unexpected {page or "photo"} size or frame count: {shape}, {v["nb_read_frames"]}'
            )
        if not picture:
            if (
                len(audio) != 1
                or abs(float(v["duration"]) - 1) > 0.05
                or abs(float(audio[0]["duration"]) - 1) > 0.05
            ):
                raise RuntimeError("Video/audio duration mismatch")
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

    export(png)
    export(clip, "视频补帧")
    export(clip, "视频超分")
