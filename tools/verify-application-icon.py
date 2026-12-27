"""Verify Windows EXE icon resources without executing the EXE."""

import argparse
import ctypes as c
from pathlib import Path
import struct


def ico_images(path):
    data = path.read_bytes()
    reserved, kind, count = struct.unpack_from("<HHH", data)
    if reserved or kind != 1 or not count:
        raise ValueError(f"Not an ICO: {path}")
    result = []
    for index in range(count):
        w, h, _, _, _, _, size, offset = struct.unpack_from(
            "<BBBBHHII", data, 6 + 16 * index
        )
        if not size or offset < 6 + 16 * count or offset + size > len(data):
            raise ValueError(f"Invalid ICO image: {path}")
        result.append((w or 256, h or 256, data[offset:offset + size]))
    return sorted(result)


def executable_icons(path):
    kernel = c.WinDLL("kernel32", use_last_error=True)
    callback_type = c.WINFUNCTYPE(c.c_int, c.c_void_p, c.c_void_p, c.c_void_p, c.c_ssize_t)
    for name, args, result in [
        ("LoadLibraryExW", [c.c_wchar_p, c.c_void_p, c.c_uint], c.c_void_p),
        ("FreeLibrary", [c.c_void_p], c.c_int),
        ("EnumResourceNamesW", [c.c_void_p, c.c_void_p, callback_type, c.c_ssize_t], c.c_int),
        ("FindResourceW", [c.c_void_p, c.c_void_p, c.c_void_p], c.c_void_p),
        ("SizeofResource", [c.c_void_p, c.c_void_p], c.c_uint),
        ("LoadResource", [c.c_void_p, c.c_void_p], c.c_void_p),
        ("LockResource", [c.c_void_p], c.c_void_p),
    ]:
        function = getattr(kernel, name)
        function.argtypes, function.restype = args, result
    module = kernel.LoadLibraryExW(str(path.resolve()), None, 0x22)
    if not module:
        raise c.WinError(c.get_last_error())

    def resource(kind, name):
        handle = kernel.FindResourceW(module, name, kind)
        if not handle:
            raise c.WinError(c.get_last_error())
        size = kernel.SizeofResource(module, handle)
        ptr = kernel.LockResource(kernel.LoadResource(module, handle))
        if not size or not ptr:
            raise ValueError(f"Unreadable resource in {path}")
        return c.string_at(ptr, size)

    groups = []
    errors = []

    @callback_type
    def collect(_module, _kind, name, _param):
        try:
            data = resource(14, name)  # RT_GROUP_ICON
            reserved, kind, count = struct.unpack_from("<HHH", data)
            if reserved or kind != 1 or len(data) != 6 + 14 * count:
                raise ValueError(f"Invalid icon group in {path}")
            images = []
            for index in range(count):
                w, h, _, _, _, _, size, icon_id = struct.unpack_from(
                    "<BBBBHHIH", data, 6 + 14 * index
                )
                bitmap = resource(3, icon_id)  # RT_ICON
                if len(bitmap) != size:
                    raise ValueError(f"Invalid icon resource size in {path}")
                images.append((w or 256, h or 256, bitmap))
            groups.append(sorted(images))
            return 1
        except Exception as error:
            errors.append(error)
            return 0

    try:
        ok = kernel.EnumResourceNamesW(module, 14, collect, 0)
        if errors:
            raise errors[0]
        if not ok and c.get_last_error() not in (1813, 1814):
            raise c.WinError(c.get_last_error())
        return groups
    finally:
        kernel.FreeLibrary(module)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("ico", type=Path)
    parser.add_argument("executables", type=Path, nargs="+")
    parser.add_argument("--absent", action="store_true", help="Confirm that this ICO is not embedded.")
    args = parser.parse_args()
    expected = ico_images(args.ico)
    for path in args.executables:
        groups = executable_icons(path)
        # The first group is what Explorer uses for the executable's icon.
        if args.absent:
            if expected in groups:
                raise ValueError(f"Unexpected icon embedded in {path}")
        elif not groups or groups[0] != expected:
            raise ValueError(f"Primary icon does not match {args.ico}: {path}")
        print(f"{path}: {'icon absent' if args.absent else str(len(expected)) + ' icon images matched'}")


if __name__ == "__main__":
    main()
