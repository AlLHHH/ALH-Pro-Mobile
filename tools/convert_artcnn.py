"""Build RGB ncnn graphs for the shipped ArtCNN C4F32_DS model from the MIT-licensed ONNX files.
Usage: python tools/convert_artcnn.py ONNX_DIRECTORY ALHProMobile/Assets/models/upx
Source: https://github.com/Artoriuz/ArtCNN/blob/main/ONNX/ArtCNN_C4F32.onnx
Requires numpy and onnx. Weights are stored as FP32. No retraining or runtime download.
"""
import hashlib
import sys
from pathlib import Path
import numpy as np
import onnx

DS_HASH = "44b9e9bb2e5c3846f52cf354792a20b736554c39837561741fc17aec01046d85"
SOURCE_HASH = "b1a1130469a0538d4484fc3d6ca39854ef3906a3a01df8799997b6ed0408f6ea"


def load(source, digest):
    if hashlib.sha256(source.read_bytes()).hexdigest() != digest:
        raise ValueError("Unexpected ArtCNN release")
    graph = onnx.load(source).graph
    weights = {item.name: onnx.numpy_helper.to_array(item) for item in graph.initializer}
    conv = [node for node in graph.node if node.op_type == "Conv"]
    return conv, weights


def convert(models, dest, scale, sharpen):
    layers, binary = [], bytearray()

    def layer(kind, inputs, outputs, params=""):
        names = " ".join(inputs + outputs)
        layers.append(f"{kind} l{len(layers)} {len(inputs)} {len(outputs)} {names} {params}".rstrip())

    def convolution(src, dst, kernel, bias, relu=False):
        channels, _, k, _ = kernel.shape
        activation = " 9=1" if relu else ""
        layer("Convolution", [src], [dst],
              f"0={channels} 1={k} 4={k // 2} 5=1 6={kernel.size}{activation}")
        binary.extend(b"\0" * 4)
        for values in (kernel, bias):
            binary.extend(values.astype("<f4").tobytes())

    # BT.709 full-range luminance. Interpolate RGB minus Y separately so
    # the network never changes hue or applies extra denoising to chroma.
    y = np.array([.2126, .7152, .0722])
    layer("Input", [], ["data"])
    layer("Split", ["data"], ["mono", "rgb"])
    convolution("mono", "Y0", y.reshape(1, 3, 1, 1), np.zeros(1))
    convolution("rgb", "uv", (np.eye(3) - y).reshape(3, 3, 1, 1), np.zeros(3))
    layer("Interp", ["uv"], ["chroma"], f"0=3 1={scale}.0 2={scale}.0")
    # For 4x only the one-channel result goes through a second doubling.
    # 3x uses the existing high-quality 4x-to-3x tile renderer.
    current = "Y0"
    for stage in range(1 if scale == 2 else 2):
        # Denoise/sharpen only the first pass, never sharpen the same edge twice.
        conv, weights = models[1 if sharpen and stage == 0 else 0]
        p = f"s{stage}_"
        for index, node in enumerate(conv):
            dest_name = p + str(index)
            convolution(current, dest_name, weights[node.input[1]], weights[node.input[2]], 1 <= index <= 4)
            current = dest_name
            if index == 0:
                layer("Split", [current], [p+"res", p+"next"])
                current = p+"next"
            if index == 5:
                layer("BinaryOp", [current, p+"res"], [p+"sum"], "0=0")
                current = p+"sum"
        layer("PixelShuffle", [current], [p+"up"], "0=2")
        layer("Clip", [p+"up"], [p+"clip"], "0=0.0 1=1.0")
        current = p+"clip"
    layer("BinaryOp", ["chroma", current], ["combined"], "0=0")
    layer("Clip", ["combined"], ["output"], "0=0.0 1=1.0")
    blobs = sum(int(line.split()[3]) for line in layers)
    suffix = "_ds" if sharpen else ""
    base = dest / f"artcnn_c4f32{suffix}_x{scale}.ncnn"
    Path(str(base)+".param").write_bytes(
        (f"7767517\n{len(layers)} {blobs}\n" + "\n".join(layers) + "\n").encode())
    Path(str(base)+".bin").write_bytes(binary)


if __name__ == "__main__":
    source = Path(sys.argv[1])
    models = (load(source / "ArtCNN_C4F32.onnx", SOURCE_HASH),
              load(source / "ArtCNN_C4F32_DS.onnx", DS_HASH))
    for scale in (2, 4):
        convert(models, Path(sys.argv[2]), scale, True)
