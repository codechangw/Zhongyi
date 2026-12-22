"""Package the rendered PNG icon sizes into a single multi-resolution Windows .ico."""
import os
import struct
import sys


def main():
    if len(sys.argv) != 3:
        raise SystemExit("usage: build_ico.py <png-dir> <output.ico>")
    source_dir, output_path = sys.argv[1], sys.argv[2]
    sizes = [256, 128, 64, 48, 32, 24, 20, 16]
    images = []
    for size in sizes:
        with open(os.path.join(source_dir, "icon_%d.png" % size), "rb") as fh:
            images.append((size, fh.read()))

    header = struct.pack("<HHH", 0, 1, len(images))
    offset = 6 + 16 * len(images)
    entries = bytearray()
    for size, payload in images:
        dimension = 0 if size >= 256 else size
        entries.extend(struct.pack("<BBBBHHII", dimension, dimension, 0, 0, 1, 32, len(payload), offset))
        offset += len(payload)

    os.makedirs(os.path.dirname(os.path.abspath(output_path)), exist_ok=True)
    with open(output_path, "wb") as fh:
        fh.write(header)
        fh.write(entries)
        for _, payload in images:
            fh.write(payload)


if __name__ == "__main__":
    main()
