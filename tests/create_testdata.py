#!/usr/bin/env python3
"""Creates the deterministic test tree used by tests/ScannerSmokeTests.

Usage:
    python tests/create_testdata.py [target_dir]

The generated tree contains 144 files (~129 MB) with nested folders, a 60-file
and a 72-file direct-file group, hidden files/folders, a node_modules folder and
*.tmp files for exclusion tests.
"""
import os
import shutil
import subprocess
import sys


def mkfile(root, rel, size):
    path = os.path.join(root, rel)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        chunk = bytes([(sum(rel.encode()) + i) % 251 for i in range(4096)])
        left = size
        while left > 0:
            n = min(left, len(chunk))
            f.write(chunk[:n])
            left -= n
    return path


def main():
    root = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else r"D:\code\temp2\ts_testdata")
    if os.path.exists(root):
        shutil.rmtree(root)

    files = {
        "projects/alpha/src/main.cs": 130 * 1024,
        "projects/alpha/src/util.cs": 40 * 1024,
        "projects/alpha/README.md": 3 * 1024,
        "projects/beta/data.bin": 3 * 1024 * 1024,
        "projects/beta/notes.txt": 2 * 1024,
        "media/video1.bin": 8 * 1024 * 1024,
        "media/video2.bin": 4 * 1024 * 1024,
        "media/audio.mp3": 1536 * 1024,
        "cache/node_modules/pkg/index.js": 2 * 1024 * 1024,
        "cache/node_modules/top.tmp": 1024 * 1024,
        "cache/build.tmp": 600 * 1024,
        "largefile.dat": 12 * 1024 * 1024,
        ".hidden/secret.bin": 1024 * 1024,
        "hiddenfile.txt": 512 * 1024,
    }
    for rel, size in files.items():
        mkfile(root, rel, size)

    for i in range(60):
        mkfile(root, "docs/file_%02d.txt" % i, (i * 37 + 11) * 1024)
    os.makedirs(os.path.join(root, "emptydir"), exist_ok=True)
    for i in range(70):
        mkfile(root, "rootfile_%02d.log" % i, (i * 13 + 5) * 1024)

    if os.name == "nt":
        for rel in ("hiddenfile.txt", ".hidden"):
            subprocess.run(["attrib", "+H", os.path.join(root, rel)], check=False)

    total_files = sum(len(fs) for _, _, fs in os.walk(root))
    total_size = sum(
        os.path.getsize(os.path.join(dp, f))
        for dp, _, fs in os.walk(root)
        for f in fs
    )
    print("testdata:", root)
    print("files:", total_files, "bytes:", total_size)


if __name__ == "__main__":
    main()
