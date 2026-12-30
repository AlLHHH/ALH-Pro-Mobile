"""Optional host GL check. Run with .NET 8 and moderngl on an ES 3.1 compatible driver."""
import subprocess
import tempfile
import textwrap
from pathlib import Path
from xml.sax.saxutils import escape

import moderngl


SERVICES = Path(__file__).resolve().parents[1] / "ALHProMobile" / "Services"
FIXTURE = """
using ALHProMobile.Services;
foreach (var (w, h, dx, dy, scale) in new[] {
    (122, 126, -2, 2, 1.6), (386, 210, 3, -2, 1.7),
    (720, 1280, -6, -4, 3.1), (1920, 1080, 8, -1, 2.75),
    (3840, 2160, -12, 7, 5.1) })
{
    var path = new MotionTrajectory(w,h);
    var src = new byte[path.Size];
    var next = new byte[path.Size];
    var result = new byte[path.Size];
    new Random(w).NextBytes(src);
    // Give the coarse-to-fine matcher actual features at several scales.
    // Independent noise alone has no correlation at the coarser steps.
    for (int y=0;y<h;y++)
    for (int x=0;x<w;x++)
        src[y*w+x] = (byte)(24+src[y*w+x]/10+((x/9+y/7)%2)*74+((x/29+y/19)%2)*107);
    for (int y=0;y<h;y++)
    for (int x=0;x<w;x++)
        next[y*w+x] = x<w/5 ? src[y*w+x] :
            src[Math.Clamp(y-dy,0,h-1)*w+Math.Clamp(x-dx,0,w-1)];
    path.Measure(src,next,default);
    path.Track(src,next,0,scale,default);
    path.SampleFrame(src,result,3,default);
    for (int plane=0;plane<3;plane++)
    {
        int offset = plane == 0 ? 0 : w*h+(plane-1)*w*h/4;
        int length = plane == 0 ? w*h : w*h/4;
        if (src.AsSpan(offset,length).SequenceEqual(result.AsSpan(offset,length)))
            throw new Exception($"Empty motion fixture {w}x{h}, plane {plane}");
    }
    using var output = File.Create($"{w}x{h}.case");
    output.Write(src);
    output.Write(path.Vectors);
    output.Write(path.Activity);
    output.Write(result);
}
"""


def check(ctx, shader, path):
    w, h = map(int, path.stem.split("x"))
    size = w*h*3//2
    grid = ((w+23)//24)*((h+23)//24)*8
    raw = path.read_bytes()
    expected = raw[-size:]
    buffers = []
    try:
        for slot, data in enumerate((raw[:size], raw[size:size+grid], raw[size+grid:-size], bytes(size))):
            buffers.append(ctx.buffer(data + bytes((-len(data)) % 4)))
            buffers[-1].bind_to_storage_buffer(slot)
        shader["dims"].value = (w,h,size)
        groups = (size+255)//256
        cols = min(groups,1024)
        shader.run(cols,(groups+cols-1)//cols,1)
        ctx.memory_barrier()
        result = buffers[-1].read(size)
        if result != expected:
            i = next(i for i in range(size) if result[i] != expected[i])
            raise RuntimeError(f"{path.stem} byte {i}: GPU {result[i]}, CPU {expected[i]}")
        print(f"PASS {path.stem}: all {size} I420 bytes match", flush=True)
    finally:
        for buf in buffers:
            buf.release()


def main():
    ctx = moderngl.create_standalone_context(require=430)
    print(ctx.info["GL_RENDERER"], flush=True)
    code = (SERVICES / "MotionGles.cs").read_text(encoding="utf-8")
    shader = ctx.compute_shader(textwrap.dedent(code.split('"""')[1]).strip())
    with tempfile.TemporaryDirectory() as temp:
        tmp = Path(temp)
        src = escape(str(SERVICES / "MotionTrajectory.cs"))
        (tmp / "fixture.csproj").write_text(
            '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType>'
            '<TargetFramework>net8.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings>'
            '<AllowUnsafeBlocks>true</AllowUnsafeBlocks>'
            f'</PropertyGroup><ItemGroup><Compile Include="{src}" /></ItemGroup></Project>',
            encoding="utf-8")
        (tmp / "Program.cs").write_text(FIXTURE,encoding="utf-8")
        subprocess.run(["dotnet","run","--configuration","Release"],cwd=tmp,check=True)
        cases = sorted(tmp.glob("*.case"))
        if len(cases) != 5:
            raise RuntimeError("Missing motion fixture")
        for path in cases:
            check(ctx,shader,path)


if __name__ == "__main__":
    main()
