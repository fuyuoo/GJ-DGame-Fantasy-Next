#!/usr/bin/env python3
"""截图对照：并排、局部放大、连拍拼图、像素差，以及收集本轮 PlayMode 截图。

裁剪框统一写 x,y,w,h（像素，左上角为原点，与图片查看器一致）。合成图输出 JPEG；
像素差要用无损原图（PlayMode 截的 PNG），不要拿 JPEG 比。
用法：python -X utf8 .agents/scripts/compare_shots.py <子命令> -h
"""

from __future__ import annotations

import argparse
from datetime import datetime, timedelta
from pathlib import Path
import re
import shutil
import sys

try:
    from PIL import Image, ImageChops, ImageDraw, ImageFont
except ImportError:
    sys.exit("缺少 Pillow：pip install -r .agents/scripts/requirements.txt")

REPO = Path(__file__).resolve().parents[2]
SCREENSHOTS = REPO / "GameUnity" / "Library" / "DGame.MergeBoard.Screenshots"
RUNS = REPO / ".agents" / "runs"
GAP = 8
LABEL_SIZE = 20
QUALITY = 90


def crop_box(text):
    values = [int(value) for value in text.split(",")]
    if len(values) != 4 or values[2] <= 0 or values[3] <= 0:
        raise argparse.ArgumentTypeError(f"裁剪框写 x,y,w,h 且宽高为正：{text}")
    x, y, w, h = values
    return x, y, x + w, y + h


def load(path, box=None):
    image = Image.open(path)
    if image.mode in ("RGBA", "LA", "PA") or "transparency" in image.info:
        # 透明图先叠在中灰底上：直接转 RGB 会把透明区残留的颜色数据露出来，误判成串图。
        rgba = image.convert("RGBA")
        image = Image.alpha_composite(Image.new("RGBA", rgba.size, (128, 128, 128, 255)), rgba)
    image = image.convert("RGB")
    if box:
        if box[2] > image.width or box[3] > image.height or box[0] < 0 or box[1] < 0:
            sys.exit(f"裁剪框超出 {path}（{image.width}x{image.height}）")
        image = image.crop(box)
    return image


def scaled(image, scale):
    if scale == 1:
        return image
    size = (max(1, round(image.width * scale)), max(1, round(image.height * scale)))
    # 放大用最近邻，保留像素边缘；缩小用 LANCZOS。
    return image.resize(size, Image.NEAREST if scale > 1 else Image.LANCZOS)


def font():
    for name in ("msyh.ttc", "NotoSansCJK-Regular.ttc", "DejaVuSans.ttf"):
        try:
            return ImageFont.truetype(name, LABEL_SIZE)
        except OSError:
            continue
    return ImageFont.load_default(LABEL_SIZE)


def labelled(image, label):
    """图片上方加一条标签栏；标签栏高度固定，同一批输出尺寸可预期。"""
    band = LABEL_SIZE + GAP
    canvas = Image.new("RGB", (image.width, image.height + band), "white")
    canvas.paste(image, (0, band))
    ImageDraw.Draw(canvas).text((4, 2), label, fill="black", font=font())
    return canvas


def grid(tiles, columns):
    columns = max(1, min(columns, len(tiles)))
    rows = (len(tiles) + columns - 1) // columns
    width = max(tile.width for tile in tiles)
    height = max(tile.height for tile in tiles)
    canvas = Image.new("RGB", (columns * width + (columns - 1) * GAP, rows * height + (rows - 1) * GAP), "white")
    for index, tile in enumerate(tiles):
        canvas.paste(tile, ((index % columns) * (width + GAP), (index // columns) * (height + GAP)))
    return canvas


def save(image, output):
    output = Path(output)
    if output.suffix.lower() not in (".jpg", ".jpeg"):
        sys.exit(f"输出用 JPEG（.jpg）：{output}")
    output.parent.mkdir(parents=True, exist_ok=True)
    image.save(output, "JPEG", quality=QUALITY)
    print(f"{display(output)} {image.width}x{image.height}")


def display(path):
    path = Path(path).resolve()
    return path.relative_to(REPO).as_posix() if path.is_relative_to(REPO) else str(path)


def labels_for(images, labels):
    names = labels.split(",") if labels else [Path(image).stem for image in images]
    if len(names) != len(images):
        sys.exit(f"--labels 有 {len(names)} 个，图片有 {len(images)} 张")
    return names


def zoom(args):
    save(scaled(load(args.image, args.crop), args.scale), args.output)


def sheet(args):
    """按网格拼图；side 是只有一行的 sheet（columns 为 0）。"""
    tiles = [labelled(scaled(load(image, args.crop), args.scale), name)
             for image, name in zip(args.images, labels_for(args.images, args.labels))]
    save(grid(tiles, args.columns or len(tiles)), args.output)


def diff(args):
    first, second = load(args.first, args.crop), load(args.second, args.crop)
    if first.size != second.size:
        sys.exit(f"尺寸不同：{first.size} 与 {second.size}")
    # 任一通道差值超过阈值算一个差异像素。
    delta = ImageChops.difference(first, second).convert("RGB")
    mask = Image.eval(delta, lambda value: 255 if value > args.threshold else 0)
    r, g, b = mask.split()
    mask = ImageChops.lighter(ImageChops.lighter(r, g), b)
    count = mask.histogram()[255]
    total = first.width * first.height
    bbox = mask.getbbox()
    offset = (args.crop[0], args.crop[1]) if args.crop else (0, 0)
    where = "无" if bbox is None else \
        f"{bbox[0] + offset[0]},{bbox[1] + offset[1]},{bbox[2] - bbox[0]},{bbox[3] - bbox[1]}"
    print(f"差异像素 {count}/{total}；差异包围框（原图坐标 x,y,w,h）{where}")
    if args.output:
        # 第一张图压暗成灰度作底，差异像素标红。
        base = Image.eval(first.convert("L"), lambda value: value // 3).convert("RGB")
        base.paste((255, 0, 0), mask=mask)
        if bbox:
            ImageDraw.Draw(base).rectangle((bbox[0] - 1, bbox[1] - 1, bbox[2], bbox[3]), outline=(255, 255, 0))
        save(scaled(base, args.scale), args.output)


def since_time(text):
    """HH:MM[:SS]（今天）、完整的 ISO 时间，或相对现在的 30s / 10m / 2h。"""
    relative = re.fullmatch(r"(\d+)([smh])", text)
    if relative:
        unit = {"s": "seconds", "m": "minutes", "h": "hours"}[relative[2]]
        return datetime.now() - timedelta(**{unit: int(relative[1])})
    try:
        if re.fullmatch(r"\d{1,2}:\d{2}(:\d{2})?", text):
            clock = datetime.strptime(text, "%H:%M:%S" if text.count(":") == 2 else "%H:%M").time()
            return datetime.combine(datetime.now().date(), clock)
        return datetime.fromisoformat(text)
    except ValueError:
        raise argparse.ArgumentTypeError(f"时间写 HH:MM[:SS]、ISO 时间或 30s/10m/2h：{text}") from None


def collect(args):
    if not args.source.is_dir():
        sys.exit(f"截图目录不存在：{display(args.source)}（PlayMode 的 Capture 只在该目录存在时才存图）")
    cutoff = args.since.timestamp()
    shots = sorted((path for path in args.source.glob(args.pattern)
                    if path.is_file() and path.stat().st_mtime >= cutoff), key=lambda path: path.stat().st_mtime)
    if not shots:
        sys.exit(f"{display(args.source)} 里没有 {args.since:%Y-%m-%d %H:%M:%S} 之后的 {args.pattern}")
    destination = RUNS / args.run / (args.into or "")
    destination.mkdir(parents=True, exist_ok=True)
    for shot in shots:
        # 原样拷贝（PNG 无损），供 diff 使用；要入库的基准再用 zoom 等子命令转 JPEG。
        print(display(shutil.copy2(shot, destination / shot.name)))


def parser():
    root = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = root.add_subparsers(dest="command", required=True)

    def common(command, handler, many=False, crop=False, scale=1.0, output=True):
        if many:
            command.add_argument("images", nargs="+", type=Path)
            command.add_argument("--labels", help="逗号分隔的标签，默认用文件名")
        command.add_argument("--crop", type=crop_box, required=crop, help="x,y,w,h，所有图用同一个裁剪框")
        command.add_argument("--scale", type=float, default=scale, help=f"缩放倍数（默认 {scale:g}），放大用最近邻")
        command.add_argument("-o", "--output", type=Path, required=output, help="输出 .jpg")
        command.set_defaults(handler=handler)

    command = commands.add_parser("side", help="多张图同一裁剪框横向并排")
    command.set_defaults(columns=0)
    common(command, sheet, many=True)

    command = commands.add_parser("zoom", help="局部放大")
    command.add_argument("image", type=Path)
    common(command, zoom, crop=True, scale=4.0)

    command = commands.add_parser("sheet", help="连拍帧按网格拼图")
    command.add_argument("--columns", type=int, default=4)
    common(command, sheet, many=True)

    command = commands.add_parser("diff", help="像素差：差异像素数与差异包围框，可选输出差异图")
    command.add_argument("first", type=Path)
    command.add_argument("second", type=Path)
    command.add_argument("--threshold", type=int, default=0, help="通道差值大于它才算差异，默认 0（逐字节相等）")
    common(command, diff, output=False)

    command = commands.add_parser("collect", help="把某时刻之后的 PlayMode 截图拷到 .agents/runs/<run>/")
    command.add_argument("--run", required=True, help="run-id，可带子目录，如 f135/t137")
    command.add_argument("--since", type=since_time, required=True, help="HH:MM[:SS]、ISO 时间或 30s/10m/2h")
    command.add_argument("--into", help="run 目录下的子目录，区分多次运行")
    command.add_argument("--pattern", default="*.png", help="文件名通配，默认 *.png")
    command.add_argument("--source", type=Path, default=SCREENSHOTS, help=argparse.SUPPRESS)
    command.set_defaults(handler=collect)
    return root


def main(argv=None):
    args = parser().parse_args(argv)
    args.handler(args)


if __name__ == "__main__":
    main()
