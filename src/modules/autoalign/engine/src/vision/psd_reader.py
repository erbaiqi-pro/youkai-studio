"""Read the saved merged pixels of 8-bit PSDs without losing extra channels.

Pillow 10's PSD RLE reader advances past `mode_channels * height` row counts,
although the PSD stores `header_channels * height` counts. CMYK + transparency
therefore shifts every plane. Keep Photoshop's saved composite and ICC profile;
do not re-render adjustment layers with a third-party compositor.
"""
import io
import struct
import zlib

import numpy as np
from PIL import Image, ImageCms, ImageOps


def _read(fp, size):
    data = fp.read(size)
    if len(data) != size:
        raise ValueError("PSD 文件不完整")
    return data


def _u32(fp):
    return struct.unpack(">I", _read(fp, 4))[0]


def read_psd_composite(path):
    with open(path, "rb") as fp:
        signature, version, _, channels, height, width, depth, mode = struct.unpack(
            ">4sH6sHIIHH", _read(fp, 26))
        if signature != b"8BPS" or version != 1 or depth != 8 or mode not in (1, 3, 4):
            raise ValueError("目前支持 8 位 RGB/CMYK/灰度 PSD；请在 Photoshop 中另存 8 位 PSD 或透明 PNG")
        if not (0 < width <= 30000 and 0 < height <= 30000 and width * height <= 100_000_000):
            raise ValueError("PSD 尺寸超出扫描限制")
        base_mode = {1: "L", 3: "RGB", 4: "CMYK"}[mode]
        color_channels = len(base_mode)
        if not color_channels <= channels <= 56:
            raise ValueError("PSD 通道数量无效")
        fp.seek(_u32(fp), 1)  # color-mode data
        resources = io.BytesIO(_read(fp, _u32(fp)))
        icc = None
        while resources.tell() < len(resources.getbuffer()):
            _read(resources, 4)
            resource_id = struct.unpack(">H", _read(resources, 2))[0]
            n = _read(resources, 1)[0]
            _read(resources, n)
            if (n + 1) % 2:
                _read(resources, 1)
            data = _read(resources, _u32(resources))
            if len(data) % 2:
                _read(resources, 1)
            if resource_id == 1039:
                icc = data
        layer_size = _u32(fp)
        layer_start = fp.tell()
        has_alpha = False
        if layer_size >= 6:
            layer_info_size = _u32(fp)
            if layer_info_size >= 2:
                has_alpha = struct.unpack(">h", _read(fp, 2))[0] < 0
        fp.seek(layer_start + layer_size)
        compression = struct.unpack(">H", _read(fp, 2))[0]
        needed = color_channels + int(has_alpha and channels > color_channels)
        planes = []
        if compression == 1:
            # The row-length table includes ALL channels, even spot/alpha channels.
            counts = np.frombuffer(_read(fp, channels * height * 2), dtype=">u2")
            for index in range(needed):
                length = int(counts[index * height:(index + 1) * height].sum())
                planes.append(Image.frombytes("L", (width, height), _read(fp, length), "packbits", "L"))
        elif compression == 0:
            planes = [Image.frombytes("L", (width, height), _read(fp, width * height)) for _ in range(needed)]
        elif compression in (2, 3):
            raw = zlib.decompress(fp.read())
            if len(raw) != width * height * channels:
                raise ValueError("PSD ZIP 像素长度无效")
            for index in range(needed):
                plane = raw[index * width * height:(index + 1) * width * height]
                if compression == 3:
                    a = np.frombuffer(plane, np.uint8).reshape(height, width)
                    plane = np.cumsum(a, axis=1, dtype=np.uint8).tobytes()
                planes.append(Image.frombytes("L", (width, height), plane))
        else:
            raise ValueError("不支持的 PSD 压缩类型")
    colors = planes[:color_channels]
    if base_mode == "CMYK":
        colors = [ImageOps.invert(p) for p in colors]
    merged = Image.merge(base_mode, colors) if color_channels > 1 else colors[0]
    if icc:
        try:
            merged = ImageCms.profileToProfile(merged, ImageCms.ImageCmsProfile(io.BytesIO(icc)),
                                              ImageCms.createProfile("sRGB"), outputMode="RGB")
        except (OSError, ValueError, ImageCms.PyCMSError) as exc:
            raise ValueError("PSD 色彩配置无法转换，请从 Photoshop 导出 sRGB PNG: " + str(exc))
    else:
        merged = merged.convert("RGB")
    merged = merged.convert("RGBA")
    if len(planes) > color_channels:
        merged.putalpha(planes[color_channels])
    return merged
