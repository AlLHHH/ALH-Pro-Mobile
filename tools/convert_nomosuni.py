"""Download, convert to ncnn FP16, and numerically validate the CC-BY-4.0 NomosUni models.

Sources (Philip Hofmann / Phhofm, https://github.com/Phhofm/models):
  - 2xNomosUni_span_multijpg (CC-BY-4.0, SPAN architecture MIT: https://github.com/hongyuanyu/SPAN)
  - 4xNomosUni_span_multijpg (CC-BY-4.0, SPAN architecture MIT: https://github.com/hongyuanyu/SPAN)
  - 2xNomosUni_compact_multijpg (CC-BY-4.0, SRVGGNetCompact)

Usage:
  python tools/convert_nomosuni.py [cache_dir] [dest_dir]
"""
from __future__ import annotations

import hashlib
import math
import os
import re
import shutil
import subprocess
import sys
import tempfile
import urllib.request
from pathlib import Path

import ncnn
import numpy as np

REPO_ROOT = Path(__file__).resolve().parents[1]
DEFAULT_DEST = REPO_ROOT / "ALHProMobile" / "Assets" / "models" / "upx"
PNNX_EXE = shutil.which("pnnx") or str(
    Path(os.environ.get("LOCALAPPDATA", "")) / "Programs" / "Python" / "Python312" / "Scripts" / "pnnx.exe"
)

ASSETS = {
    "2xNomosUni_span_multijpg_fp32_opset17.onnx": (
        "https://github.com/Phhofm/models/releases/download/2xNomosUni_span_multijpg/2xNomosUni_span_multijpg_fp32_opset17.onnx"
    ),
    "4xNomosUni_span_multijpg_fp32_opset17.onnx": (
        "https://github.com/Phhofm/models/releases/download/4xNomosUni_span_multijpg/4xNomosUni_span_multijpg_fp32_opset17.onnx"
    ),
    "2xNomosUni_compact_multijpg_fp16.param": (
        "https://github.com/Phhofm/models/releases/download/2xNomosUni_compact_multijpg/2xNomosUni_compact_multijpg_fp16.param"
    ),
    "2xNomosUni_compact_multijpg_fp16.bin": (
        "https://github.com/Phhofm/models/releases/download/2xNomosUni_compact_multijpg/2xNomosUni_compact_multijpg_fp16.bin"
    ),
    "2xNomosUni_compact_multijpg_fp32_opset17.onnx": (
        "https://github.com/Phhofm/models/releases/download/2xNomosUni_compact_multijpg/2xNomosUni_compact_multijpg_fp32_opset17.onnx"
    ),
}

PTH_FALLBACKS = {
    "2xNomosUni_span_multijpg.pth": (
        "https://github.com/Phhofm/models/releases/download/2xNomosUni_span_multijpg/2xNomosUni_span_multijpg.pth"
    ),
    "4xNomosUni_span_multijpg.pth": (
        "https://github.com/Phhofm/models/releases/download/4xNomosUni_span_multijpg/4xNomosUni_span_multijpg.pth"
    ),
    "2xNomosUni_compact_multijpg.pth": (
        "https://github.com/Phhofm/models/releases/download/2xNomosUni_compact_multijpg/2xNomosUni_compact_multijpg.pth"
    ),
}


def download_file(url: str, dest: Path) -> Path:
    if dest.exists() and dest.stat().st_size > 0:
        print(f"  [cache] {dest.name} ({dest.stat().st_size:,} B)")
        return dest
    dest.parent.mkdir(parents=True, exist_ok=True)
    import ssl
    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    ctx.minimum_version = ssl.TLSVersion.TLSv1_2
    ctx.maximum_version = ssl.TLSVersion.TLSv1_2
    ctx.load_default_certs()
    errors = []
    for candidate in (url, f"https://gh-proxy.com/{url}"):
        try:
            print(f"  [download] {candidate}")
            req = urllib.request.Request(candidate, headers={"User-Agent": "ALH-Pro-Mobile-ModelTool"})
            with urllib.request.urlopen(req, timeout=45, context=ctx) as resp:
                data = resp.read()
            if not data:
                raise RuntimeError("Empty download")
            tmp = dest.with_suffix(dest.suffix + ".tmp")
            tmp.write_bytes(data)
            tmp.replace(dest)
            print(f"  [saved] {dest.name} ({len(data):,} B)")
            return dest
        except Exception as exc:
            errors.append(f"{candidate}: {exc}")
    raise RuntimeError("Download failed:\n" + "\n".join(errors))


def inspect_param(param_path: Path, scale: int, sample_side: int = 64) -> None:
    lines = param_path.read_text(encoding="utf-8").splitlines()
    print(f"  [param] {param_path.name}: header={lines[1] if len(lines) > 1 else '?'}")
    bad = []
    for idx, line in enumerate(lines[2:], start=3):
        parts = line.split()
        if not parts:
            continue
        op = parts[0]
        if op in ("Reshape", "Interp", "Slice", "Crop", "Padding"):
            print(f"    L{idx}: {line}")
        if op == "Interp":
            # Check for hardcoded output height/width (keys 3= or 4=)
            if re.search(r"\b[34]=", line):
                bad.append((idx, line))
        if op == "Reshape":
            # Check for hardcoded spatial dim equal to sample_side or sample_side*scale
            for m in re.finditer(r"\b[01]=(\d+)", line):
                val = int(m.group(1))
                if val in (sample_side, sample_side * scale, sample_side * sample_side):
                    bad.append((idx, line))
    if bad:
        print(f"  [warn] Potential hardcoded spatial dims in {param_path.name}: {bad}")


def ensure_trailing_clip(param_path: Path) -> None:
    lines = [l for l in param_path.read_text(encoding="utf-8").splitlines() if l.strip()]
    if len(lines) < 3:
        raise ValueError(f"Invalid param file: {param_path}")
    last = lines[-1].split()
    if last[0] == "Clip":
        print(f"  [clip] {param_path.name} already ends with Clip")
        return
    # Rename the last output blob so Clip outputs under the original final blob name.
    # Param line format: OpType LayerName nIn nOut in0..inN out0..outM params...
    n_in = int(last[2])
    n_out = int(last[3])
    if n_out != 1:
        raise ValueError(f"Expected 1 output on final layer of {param_path.name}, got {n_out}: {lines[-1]}")
    out_idx = 4 + n_in
    final_blob = last[out_idx]
    pre_clip = f"{final_blob}_preclip"
    last[out_idx] = pre_clip
    lines[-1] = " ".join(last)
    lines.append(f"Clip clip_out 1 1 {pre_clip} {final_blob} 0=0.000000e+00 1=1.000000e+00")
    layer_count = len(lines) - 2
    blob_count = sum(int(l.split()[3]) for l in lines[2:])
    lines[1] = f"{layer_count} {blob_count}"
    param_path.write_text("\n".join(lines) + "\n", encoding="utf-8")
    print(f"  [clip] appended Clip [0,1] to {param_path.name} -> {layer_count} layers, {blob_count} blobs")


def fix_hardcoded_interp_if_any(param_path: Path, scale: int, sample_side: int = 64) -> None:
    lines = param_path.read_text(encoding="utf-8").splitlines()
    changed = False
    target_side = sample_side * scale
    for i in range(2, len(lines)):
        parts = lines[i].split()
        if not parts or parts[0] != "Interp":
            continue
        kv = {}
        for tok in parts[4 + int(parts[2]) + int(parts[3]):]:
            if "=" in tok:
                k, v = tok.split("=", 1)
                kv[k] = v
        # If hardcoded out_h/out_w matches sample_side * scale, replace with dynamic scale factor.
        if kv.get("3") == str(target_side) and kv.get("4") == str(target_side):
            kv.pop("3", None)
            kv.pop("4", None)
            kv["1"] = f"{float(scale):.6e}"
            kv["2"] = f"{float(scale):.6e}"
            head = parts[:4 + int(parts[2]) + int(parts[3])]
            tail = [f"{k}={v}" for k, v in sorted(kv.items(), key=lambda x: int(x[0]))]
            lines[i] = " ".join(head + tail)
            changed = True
            print(f"  [fix] converted hardcoded Interp to dynamic {scale}x in {param_path.name}")
    if changed:
        param_path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def convert_with_pnnx(onnx_path: Path, out_param: Path, out_bin: Path, scale: int, work_dir: Path) -> None:
    if not Path(PNNX_EXE).exists():
        raise FileNotFoundError(f"pnnx not found: {PNNX_EXE}")
    local_onnx = work_dir / onnx_path.name
    if onnx_path.resolve() != local_onnx.resolve():
        shutil.copy2(onnx_path, local_onnx)
    stem = local_onnx.with_suffix("")
    tmp_param = Path(f"{stem}.ncnn.param")
    tmp_bin = Path(f"{stem}.ncnn.bin")
    tmp_pnnx_param = Path(f"{stem}.pnnx.param")
    tmp_pnnx_bin = Path(f"{stem}.pnnx.bin")
    for p in (tmp_param, tmp_bin, tmp_pnnx_param, tmp_pnnx_bin):
        if p.exists():
            p.unlink()
    cmd = [
        PNNX_EXE,
        str(local_onnx),
        "inputshape=[1,3,64,64]",
        "fp16=1",
        f"ncnnparam={tmp_param}",
        f"ncnnbin={tmp_bin}",
        f"pnnxparam={tmp_pnnx_param}",
        f"pnnxbin={tmp_pnnx_bin}",
    ]
    print(f"  [pnnx] {' '.join(cmd)}")
    res = subprocess.run(cmd, cwd=str(work_dir), capture_output=True, text=True, timeout=180)
    if res.returncode != 0 or not tmp_param.exists() or not tmp_bin.exists():
        raise RuntimeError(
            f"pnnx failed ({res.returncode}) for {onnx_path.name}\nSTDOUT:\n{res.stdout}\nSTDERR:\n{res.stderr}"
        )
    shutil.copy2(tmp_param, out_param)
    shutil.copy2(tmp_bin, out_bin)
    fix_hardcoded_interp_if_any(out_param, scale)
    ensure_trailing_clip(out_param)
    inspect_param(out_param, scale)


def make_test_image(h: int, w: int, seed: int = 1234) -> np.ndarray:
    rng = np.random.default_rng(seed)
    yy = np.linspace(0.0, 1.0, h, dtype=np.float32)[:, None]
    xx = np.linspace(0.0, 1.0, w, dtype=np.float32)[None, :]
    ch = []
    for c in range(3):
        base = (xx * 0.7 + yy * 0.3) * (0.6 + 0.2 * c)
        wave = 0.08 * np.sin((xx * (12 + c * 5) + yy * (7 + c * 3)) * math.pi)
        noise = rng.uniform(-0.02, 0.02, size=(h, w)).astype(np.float32)
        ch.append(np.clip(base + wave + noise, 0.0, 1.0))
    return np.stack(ch, axis=0)  # CHW float32


def run_ncnn(param_path: Path, bin_path: Path, chw: np.ndarray) -> np.ndarray:
    net = ncnn.Net()
    net.opt.use_vulkan_compute = False
    net.opt.num_threads = 4
    if net.load_param(str(param_path)) != 0:
        raise RuntimeError(f"ncnn load_param failed: {param_path}")
    if net.load_model(str(bin_path)) != 0:
        raise RuntimeError(f"ncnn load_model failed: {bin_path}")
    in_name = net.input_names()[0]
    out_name = net.output_names()[0]
    # Keep the backing ndarray alive until extraction finishes; ncnn.Mat borrows it.
    buf = np.ascontiguousarray(chw, dtype=np.float32)
    mat_in = ncnn.Mat(buf)
    with net.create_extractor() as ex:
        ret = ex.input(in_name, mat_in)
        if ret != 0:
            raise RuntimeError(f"ncnn extractor input({in_name}) failed: {ret}")
        ret, mat_out = ex.extract(out_name)
        if ret != 0:
            raise RuntimeError(f"ncnn extractor extract({out_name}) failed: {ret}")
    out = np.array(mat_out, dtype=np.float32, copy=True)
    _ = buf
    return out


def make_reference_runner(onnx_path: Path, pth_name: str, cache_dir: Path):
    try:
        import onnxruntime as ort

        sess = ort.InferenceSession(str(onnx_path), providers=["CPUExecutionProvider"])
        in_name = sess.get_inputs()[0].name

        def run_ort(chw: np.ndarray) -> np.ndarray:
            arr = sess.run(None, {in_name: chw[None, ...]})[0][0]
            return np.clip(arr.astype(np.float32), 0.0, 1.0)

        return "onnxruntime", run_ort
    except Exception as exc:
        print(f"  [ref] onnxruntime unavailable ({exc}), trying spandrel+torch")
        import spandrel
        import torch

        pth_path = download_file(PTH_FALLBACKS[pth_name], cache_dir / pth_name)
        desc = spandrel.ModelLoader().load_from_file(str(pth_path))
        model = desc.model.eval()

        def run_torch(chw: np.ndarray) -> np.ndarray:
            with torch.no_grad():
                t = torch.from_numpy(chw[None, ...])
                y = model(t)[0].cpu().numpy()
            return np.clip(y.astype(np.float32), 0.0, 1.0)

        return "spandrel+torch", run_torch


def compute_metrics(ref: np.ndarray, got: np.ndarray) -> tuple[float, float, float]:
    diff = np.abs(ref.astype(np.float64) - got.astype(np.float64))
    max_diff = float(diff.max())
    mean_diff = float(diff.mean())
    mse = float((diff * diff).mean())
    psnr = 10.0 * math.log10(1.0 / (mse + 1e-12))
    return max_diff, mean_diff, psnr


def sha256_hex(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest().upper()


def validate_model(
    label: str,
    param_path: Path,
    bin_path: Path,
    onnx_path: Path,
    pth_name: str,
    scale: int,
    cache_dir: Path,
) -> float:
    print(f"\n=== Validating {label} (scale={scale}x) ===")
    ref_kind, ref_fn = make_reference_runner(onnx_path, pth_name, cache_dir)
    print(f"  [ref] using {ref_kind}")
    min_psnr = float("inf")
    for h, w in ((64, 64), (96, 128), (257, 257)):
        chw = make_test_image(h, w, seed=1000 + h * 7 + w)
        got = run_ncnn(param_path, bin_path, chw)
        want_shape = (3, h * scale, w * scale)
        if got.shape != want_shape:
            raise AssertionError(f"{label} {w}x{h}: shape {got.shape} != {want_shape}")
        if not np.all(np.isfinite(got)):
            raise AssertionError(f"{label} {w}x{h}: NaN/Inf detected")
        if float(np.abs(got).max()) == 0.0:
            raise AssertionError(f"{label} {w}x{h}: all zeros output")
        if float(got.min()) < -1e-4 or float(got.max()) > 1.0 + 1e-4:
            raise AssertionError(f"{label} {w}x{h}: out of [0,1] range [{got.min()}, {got.max()}]")
        ref = ref_fn(chw)
        if ref.shape != want_shape:
            raise AssertionError(f"{label} ref {w}x{h}: shape {ref.shape} != {want_shape}")
        max_d, mean_d, psnr = compute_metrics(ref, got)
        ch_bias = np.abs(ref.mean(axis=(1, 2)) - got.mean(axis=(1, 2))).max()
        print(
            f"  [check] {w}x{h} -> {got.shape[2]}x{got.shape[1]}: "
            f"PSNR={psnr:.2f} dB, max={max_d:.5f}, mean={mean_d:.6f}, ch_bias={ch_bias:.6f}"
        )
        if psnr < 42.0:
            raise AssertionError(f"{label} {w}x{h}: PSNR {psnr:.2f} dB < 42 dB")
        min_psnr = min(min_psnr, psnr)
    print(f"  [sha256] {param_path.name}: {sha256_hex(param_path)}")
    print(f"  [sha256] {bin_path.name}:   {sha256_hex(bin_path)}")
    return min_psnr


def main() -> int:
    cache_dir = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(tempfile.gettempdir()) / "alh-nomosuni-cache"
    dest_dir = Path(sys.argv[2]) if len(sys.argv) > 2 else DEFAULT_DEST
    dest_dir.mkdir(parents=True, exist_ok=True)
    cache_dir.mkdir(parents=True, exist_ok=True)
    print(f"Cache dir: {cache_dir}")
    print(f"Dest dir:  {dest_dir}")
    print(f"pnnx exe:  {PNNX_EXE}")

    print("\n=== Downloading source artifacts ===")
    downloaded = {name: download_file(url, cache_dir / name) for name, url in ASSETS.items()}

    with tempfile.TemporaryDirectory(prefix="alh_pnnx_") as td:
        work_dir = Path(td)
        print("\n=== Converting 2xNomosUni_span_multijpg ===")
        span_x2_param = dest_dir / "nomosuni_span_x2.ncnn.param"
        span_x2_bin = dest_dir / "nomosuni_span_x2.ncnn.bin"
        convert_with_pnnx(
            downloaded["2xNomosUni_span_multijpg_fp32_opset17.onnx"],
            span_x2_param,
            span_x2_bin,
            2,
            work_dir,
        )

        print("\n=== Converting 4xNomosUni_span_multijpg ===")
        span_x4_param = dest_dir / "nomosuni_span_x4.ncnn.param"
        span_x4_bin = dest_dir / "nomosuni_span_x4.ncnn.bin"
        convert_with_pnnx(
            downloaded["4xNomosUni_span_multijpg_fp32_opset17.onnx"],
            span_x4_param,
            span_x4_bin,
            4,
            work_dir,
        )

    print("\n=== Preparing 2xNomosUni_compact_multijpg (official FP16 ncnn) ===")
    compact_x2_param = dest_dir / "nomosuni_compact_x2.ncnn.param"
    compact_x2_bin = dest_dir / "nomosuni_compact_x2.ncnn.bin"
    shutil.copy2(downloaded["2xNomosUni_compact_multijpg_fp16.param"], compact_x2_param)
    shutil.copy2(downloaded["2xNomosUni_compact_multijpg_fp16.bin"], compact_x2_bin)
    ensure_trailing_clip(compact_x2_param)
    inspect_param(compact_x2_param, 2)

    p1 = validate_model(
        "nomosuni_span_x2",
        span_x2_param,
        span_x2_bin,
        downloaded["2xNomosUni_span_multijpg_fp32_opset17.onnx"],
        "2xNomosUni_span_multijpg.pth",
        2,
        cache_dir,
    )
    p2 = validate_model(
        "nomosuni_span_x4",
        span_x4_param,
        span_x4_bin,
        downloaded["4xNomosUni_span_multijpg_fp32_opset17.onnx"],
        "4xNomosUni_span_multijpg.pth",
        4,
        cache_dir,
    )
    p3 = validate_model(
        "nomosuni_compact_x2",
        compact_x2_param,
        compact_x2_bin,
        downloaded["2xNomosUni_compact_multijpg_fp32_opset17.onnx"],
        "2xNomosUni_compact_multijpg.pth",
        2,
        cache_dir,
    )

    print("\n=== All upx .bin sizes (sorted ascending) ===")
    for b in sorted(dest_dir.glob("*.bin"), key=lambda p: p.stat().st_size):
        print(f"  {b.name:<44} {b.stat().st_size:>10,} B  ({b.stat().st_size / 1048576:.3f} MiB)")

    print(f"\nDONE! Min PSNR: span_x2={p1:.2f} dB, span_x4={p2:.2f} dB, compact_x2={p3:.2f} dB")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
