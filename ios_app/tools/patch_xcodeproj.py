#!/usr/bin/env python3
"""Idempotently wire the native engine into ios/Runner.xcodeproj:
Swift job/media sources, C++ core sources, models/ folder resource,
ncnn/glslang/openmp (static) + MoltenVK (dynamic, embedded) xcframeworks
from ios/Frameworks (see tools/fetch_native_deps.sh), C++17.
"""
import re
import sys
from pathlib import Path

PBX = Path(__file__).resolve().parent.parent / "ios/Runner.xcodeproj/project.pbxproj"
s = PBX.read_text()
if "AlhJobEngine.swift" in s:
    print("already patched")
    sys.exit(0)

_counter = [0x10]

def uid():
    _counter[0] += 1
    return f"A100000000000000000000{_counter[0]:02X}"

# (name, path relative to Runner group, file type, phase)
sources = [
    ("AlhJobEngine.swift", "AlhJobEngine.swift", "sourcecode.swift"),
    ("AlhMedia.swift", "AlhMedia.swift", "sourcecode.swift"),
    ("alh_ncnn.cpp", "Native/alh_ncnn.cpp", "sourcecode.cpp.cpp"),
    ("alh_frame.cpp", "Native/alh_frame.cpp", "sourcecode.cpp.cpp"),
    ("alh_image.cpp", "Native/alh_image.cpp", "sourcecode.cpp.cpp"),
    ("alh_dedup.cpp", "Native/alh_dedup.cpp", "sourcecode.cpp.cpp"),
]
headers = [
    ("alh_engine.h", "Native/alh_engine.h"),
    ("alh_api.h", "Native/alh_api.h"),
]
frameworks = ["ncnn", "glslang", "openmp", "MoltenVK"]

build_files, file_refs, group_children = [], [], []
source_phase, framework_phase, embed_phase, resource_phase = [], [], [], []

for name, path, ftype in sources:
    b, r = uid(), uid()
    build_files.append(f'\t\t{b} /* {name} in Sources */ = {{isa = PBXBuildFile; fileRef = {r} /* {name} */; }};')
    file_refs.append(f'\t\t{r} /* {name} */ = {{isa = PBXFileReference; lastKnownFileType = {ftype}; path = {path}; sourceTree = "<group>"; }};')
    group_children.append(f'\t\t\t\t{r} /* {name} */,')
    source_phase.append(f'\t\t\t\t{b} /* {name} in Sources */,')
for name, path in headers:
    r = uid()
    file_refs.append(f'\t\t{r} /* {name} */ = {{isa = PBXFileReference; lastKnownFileType = sourcecode.c.h; path = {path}; sourceTree = "<group>"; }};')
    group_children.append(f'\t\t\t\t{r} /* {name} */,')
for name in frameworks:
    b, r = uid(), uid()
    build_files.append(f'\t\t{b} /* {name}.xcframework in Frameworks */ = {{isa = PBXBuildFile; fileRef = {r} /* {name}.xcframework */; }};')
    file_refs.append(f'\t\t{r} /* {name}.xcframework */ = {{isa = PBXFileReference; lastKnownFileType = wrapper.xcframework; name = {name}.xcframework; path = Frameworks/{name}.xcframework; sourceTree = "<group>"; }};')
    framework_phase.append(f'\t\t\t\t{b} /* {name}.xcframework in Frameworks */,')
    if name == "MoltenVK":  # dynamic: embed + sign on copy
        e = uid()
        build_files.append(f'\t\t{e} /* {name}.xcframework in Embed Frameworks */ = {{isa = PBXBuildFile; fileRef = {r} /* {name}.xcframework */; settings = {{ATTRIBUTES = (CodeSignOnCopy, RemoveHeadersOnCopy, ); }}; }};')
        embed_phase.append(f'\t\t\t\t{e} /* {name}.xcframework in Embed Frameworks */,')
# models/ folder reference (repo-root models/, copied into the bundle)
b, r = uid(), uid()
build_files.append(f'\t\t{b} /* models in Resources */ = {{isa = PBXBuildFile; fileRef = {r} /* models */; }};')
file_refs.append(f'\t\t{r} /* models */ = {{isa = PBXFileReference; lastKnownFileType = folder; name = models; path = ../../models; sourceTree = "<group>"; }};')
resource_phase.append(f'\t\t\t\t{b} /* models in Resources */,')

def insert_after(anchor, lines, count=1):
    global s
    assert anchor in s, anchor
    s = s.replace(anchor, anchor + "\n" + "\n".join(lines), count)

insert_after("/* Begin PBXBuildFile section */", build_files)
insert_after("/* Begin PBXFileReference section */", file_refs)
# Runner group children (after AlhChannel.swift line in the group)
insert_after("\t\t\t\tA10000000000000000000002 /* AlhChannel.swift */,",
             group_children + [f'\t\t\t\t{r} /* models */,'])
# Sources phase of Runner target
insert_after("\t\t\t\tA10000000000000000000001 /* AlhChannel.swift in Sources */,",
             source_phase)
# Frameworks phase
insert_after("\t\t\t\t78A318202AECB46A00862997 /* FlutterGeneratedPluginSwiftPackage in Frameworks */,",
             framework_phase)
# Embed Frameworks phase (empty files list)
s = s.replace("""			dstSubfolderSpec = 10;
			files = (
			);""",
"""			dstSubfolderSpec = 10;
			files = (
""" + "\n".join(embed_phase) + """
			);""", 1)
# Resources phase of Runner target
insert_after("\t\t\t\t97C146FC1CF9000F007C117D /* Main.storyboard in Resources */,",
             resource_phase)
# C++17 everywhere (project-level configs carry gnu++0x)
s = s.replace('CLANG_CXX_LANGUAGE_STANDARD = "gnu++0x";',
              'CLANG_CXX_LANGUAGE_STANDARD = "gnu++17";')
PBX.write_text(s)
print("patched", PBX)
